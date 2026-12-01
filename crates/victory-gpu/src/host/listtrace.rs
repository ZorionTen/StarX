//! The last commands a host list recorded, for naming the one that made its
//! `Close` fail (`VICTORY_LIST_TRACE=1`, a release build too).
//!
//! The debug layer names that command, but it cannot be turned on here: it
//! wants the Graphics Tools package, installed by an administrator
//! (`0x887A002D`), so a run has nothing but `Close`'s E_INVALIDARG
//! ("The parameter is incorrect") to go on.
//!
//! A ring of the last [`KEPT`] commands is kept, one per call site that
//! records into a host list, with what that site had at hand: the two
//! buffers or textures, the offsets, sizes and subresources, a texture
//! copy's destination texel. Where the resources are at hand the ranges are
//! checked against their own descriptions, and an overrun is marked in the
//! ring and warned of once per call site: those are the commands a list
//! would refuse to close on.
//!
//! The ring is every list's, eight thousand entries deep (some 200 lists
//! close a frame, so a frame's commands fit): a dump filters it to the list
//! that failed and says whether all of that list's commands were still in it.
//!
//! Off (the default: `VICTORY_LIST_TRACE` unset, or not `1`) every site pays
//! one load of the switch and returns.
use super::*;
use std::collections::HashMap;
use std::fmt::Write as _;

/// How many of the last commands recorded are kept: a frame's worth.
pub(crate) const KEPT: usize = 8192;

/// How many of a list's commands a dump writes out, the newest ones.
const SHOWN: usize = 256;

/// How many lists' sums are kept ([`Ring::totals`]): far more than a
/// recording names (some 200 lists close a frame, and a list address is only
/// reused after its sum was reset). A run that reaches this is not one a
/// trace is read for, and even then only the list that has gone longest
/// without recording has its sum let go.
const LISTS: usize = 65536;

/// A copy ran past the end of a buffer, or named a subresource the texture
/// does not have: the entry's `flags` word's bit 0.
const SUSPECT: u32 = 1;

/// One command recorded on a host list, in as little as names it.
#[derive(Clone, Copy)]
pub(crate) struct Entry {
    /// What was recorded: `copy_buffer`, `copy_texture`, `copy_resource`,
    /// `resolve`, `resolve_queries`, `end_query`, `indirect`, or `other`.
    kind: &'static str,
    /// The list it was recorded into.
    list: usize,
    /// Its number among the commands recorded so far, all lists'.
    seq: u64,
    /// The destination buffer or texture, or a query's heap.
    dst: usize,
    /// The source buffer or texture, or an execution's arguments.
    src: usize,
    /// Where in the destination. A copy into a texture: its x in the low 32
    /// bits, its y in the high 32.
    dst_at: u64,
    /// Where in the source, or a resolve's source subresource.
    src_at: u64,
    /// The bytes copied (`copy_buffer`: the copy's length).
    size: u64,
    /// A texture copy's, or a resolve's, destination subresource (`u32::MAX`
    /// when the source is a buffer's footprint).
    subresource: u32,
    /// A copy into a texture's z.
    at_z: u32,
    /// [`SUSPECT`] when it does not hold up against the resources' own
    /// descriptions.
    flags: u32,
}

/// What an empty slot of the ring holds (`kind` is the "no command" tell).
const EMPTY: Entry = Entry {
    kind: "",
    list: 0,
    seq: 0,
    dst: 0,
    src: 0,
    dst_at: 0,
    src_at: 0,
    size: 0,
    subresource: 0,
    at_z: 0,
    flags: 0,
};

const _: () = assert!(std::mem::size_of::<Entry>() == 88);

/// What one list has recorded in the current recording.
#[derive(Clone, Copy)]
struct Totals {
    /// Its commands.
    operations: u64,
    /// The bytes its `copy_buffer`s moved.
    bytes: u64,
    /// Its commands marked [`SUSPECT`].
    suspects: u64,
    /// The trace's number when its recording began ([`began`]), so a
    /// recycled list's earlier recording is not counted.
    from: u64,
    /// The trace's number when it last recorded or was reset: when [`LISTS`]
    /// is reached the smallest of these is let go, and a list still
    /// recording is never that one.
    seen: u64,
}

/// The ring, and what each list recorded in all.
struct Ring {
    entries: [Entry; KEPT],
    /// Where the next one goes.
    next: usize,
    /// How many of the slots hold a command (up to [`KEPT`]).
    filled: usize,
    /// Each list's sums, by its address, made by its first command.
    totals: Option<HashMap<usize, Totals>>,
}

static RING: Mutex<Ring> = Mutex::new(Ring {
    entries: [EMPTY; KEPT],
    next: 0,
    filled: 0,
    totals: None,
});
/// How many commands were recorded so far, all lists' ([`Entry::seq`]).
static SEQ: AtomicU64 = AtomicU64::new(0);
/// How many host copies were released while a list not yet reset named them
/// ([`released_while_named`]).
static RELEASED: AtomicU64 = AtomicU64::new(0);
/// [`SEQ`] when the last of those was released.
static RELEASED_AT: AtomicU64 = AtomicU64::new(0);

/// Whether the ring is kept at all: `VICTORY_LIST_TRACE=1`
/// ([`crate::asked_for`], which is on only for exactly `1`). Read once;
/// every call site pays this one load and returns when it is off.
fn on() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| crate::asked_for!("VICTORY_LIST_TRACE"))
}

/// A live object's address, as the ring writes one down.
pub(crate) fn raw<T: Interface>(object: &T) -> usize {
    object.as_raw() as usize
}

/// A `CopyBufferRegion`, its two ranges checked against the buffers'
/// lengths: a copy past either end is a command the list will not close on.
pub(crate) fn copy_buffer(
    site: &'static str,
    list: &ID3D12GraphicsCommandList,
    dst: &ID3D12Resource,
    dst_at: u64,
    src: &ID3D12Resource,
    src_at: u64,
    size: u64,
) {
    if !on() {
        return;
    }
    let (dst_len, src_len) = (buffer_len(dst), buffer_len(src));
    let over = |at: u64, len: Option<u64>| len.is_some_and(|len| at.saturating_add(size) > len);
    let suspect = over(dst_at, dst_len) || over(src_at, src_len);
    if suspect {
        warn(
            site,
            format_args!(
                "dst {:#x}+{dst_at:#x} of {dst_len:?}, src {:#x}+{src_at:#x} of {src_len:?}, {size:#x} bytes",
                raw(dst),
                raw(src)
            ),
            "a copy past the end of its buffer was recorded into a host list (VICTORY_LIST_TRACE=1)",
        );
    }
    record(Entry {
        kind: "copy_buffer",
        list: raw(list),
        seq: 0,
        dst: raw(dst),
        src: raw(src),
        dst_at,
        src_at,
        size,
        flags: if suspect { SUSPECT } else { 0 },
        ..EMPTY
    });
}

/// A `CopyTextureRegion` into `dst` at `at`: the destination's subresource
/// count is checked, the source's subresource (or footprint) is only written
/// down. `src` is an address because a footprint copy's source is a buffer
/// the call sites hold as a bare pointer; `u32::MAX` for `subresource` says
/// it is a footprint and no subresource of a texture.
pub(crate) fn copy_texture(
    site: &'static str,
    list: &ID3D12GraphicsCommandList,
    dst: &ID3D12Resource,
    at: (u32, u32, u32),
    src: usize,
    subresource: u32,
) {
    if !on() {
        return;
    }
    let subresources = subresources(dst);
    let suspect = subresource != u32::MAX && subresources.is_some_and(|n| subresource >= n);
    if suspect {
        warn(
            site,
            format_args!(
                "dst {:#x} subresource {subresource} of {subresources:?}, at {},{},{}",
                raw(dst), at.0, at.1, at.2
            ),
            "a copy into a subresource its texture does not have was recorded into a host list (VICTORY_LIST_TRACE=1)",
        );
    }
    record(Entry {
        kind: "copy_texture",
        list: raw(list),
        seq: 0,
        dst: raw(dst),
        src,
        dst_at: u64::from(at.0) | u64::from(at.1) << 32,
        at_z: at.2,
        subresource,
        flags: if suspect { SUSPECT } else { 0 },
        ..EMPTY
    });
}

/// A `CopyResource`: two copies of one shape, or the list will not close on
/// it.
///
/// `title` is the pair of title resources the host pair stands for, which
/// both call sites in `crate::list` hold (the host copy of each): the
/// addresses say which of the title's copies this one is, the descriptions
/// say how the host pair came to differ. A whole copy names no subresource
/// and no extent of its own, so there is none to write down.
pub(crate) fn copy_resource(
    site: &'static str,
    list: &ID3D12GraphicsCommandList,
    dst: &ID3D12Resource,
    src: &ID3D12Resource,
    title: (usize, usize),
) {
    if !on() {
        return;
    }
    let suspect = !same_shape(dst, src);
    if suspect {
        warn(
            site,
            format_args!(
                "dst {:#x} [{}], src {:#x} [{}], differ={}, title dst {:#x} src {:#x}",
                raw(dst),
                shape(dst),
                raw(src),
                shape(src),
                differing(dst, src),
                title.0,
                title.1
            ),
            "a copy between resources of unlike descriptions was recorded into a host list (VICTORY_LIST_TRACE=1)",
        );
    }
    record(Entry {
        kind: "copy_resource",
        list: raw(list),
        seq: 0,
        dst: raw(dst),
        src: raw(src),
        flags: if suspect { SUSPECT } else { 0 },
        ..EMPTY
    });
}

/// A `ResolveSubresource`, its two subresources checked against the
/// textures' own counts.
pub(crate) fn resolve(
    site: &'static str,
    list: &ID3D12GraphicsCommandList,
    dst: &ID3D12Resource,
    dst_sub: u32,
    src: &ID3D12Resource,
    src_sub: u32,
) {
    if !on() {
        return;
    }
    let (dst_n, src_n) = (subresources(dst), subresources(src));
    let suspect = dst_n.is_some_and(|n| dst_sub >= n) || src_n.is_some_and(|n| src_sub >= n);
    if suspect {
        warn(
            site,
            format_args!(
                "dst {:#x} subresource {dst_sub} of {dst_n:?}, src {:#x} subresource {src_sub} of {src_n:?}",
                raw(dst),
                raw(src)
            ),
            "a resolve of a subresource its texture does not have was recorded into a host list (VICTORY_LIST_TRACE=1)",
        );
    }
    record(Entry {
        kind: "resolve",
        list: raw(list),
        seq: 0,
        dst: raw(dst),
        src: raw(src),
        src_at: u64::from(src_sub),
        subresource: dst_sub,
        flags: if suspect { SUSPECT } else { 0 },
        ..EMPTY
    });
}

/// An `EndQuery` of a timestamp (`crate::cardmeter`, the list's own notes).
#[cfg(feature = "diagnostics")]
pub(crate) fn end_query(
    list: &ID3D12GraphicsCommandList,
    heap: &ID3D12QueryHeap,
    kind: D3D12_QUERY_TYPE,
    at: u32,
) {
    if !on() {
        return;
    }
    record(Entry {
        kind: "end_query",
        list: raw(list),
        seq: 0,
        dst: raw(heap),
        dst_at: u64::from(at),
        subresource: kind.0 as u32,
        ..EMPTY
    });
}

/// A `ResolveQueryData`: `count` results from `at` in the heap into a
/// buffer. (A heap has no description to check the range against.)
#[cfg(feature = "diagnostics")]
pub(crate) fn resolve_queries(
    list: &ID3D12GraphicsCommandList,
    heap: &ID3D12QueryHeap,
    kind: D3D12_QUERY_TYPE,
    at: u32,
    count: u32,
    buffer: &ID3D12Resource,
) {
    if !on() {
        return;
    }
    record(Entry {
        kind: "resolve_queries",
        list: raw(list),
        seq: 0,
        dst: raw(buffer),
        src: raw(heap),
        src_at: u64::from(at),
        size: u64::from(count),
        subresource: kind.0 as u32,
        ..EMPTY
    });
}

/// An `ExecuteIndirect`. A signature has no description to read its stride
/// from, so the records are only written down.
pub(crate) fn indirect(
    list: &ID3D12GraphicsCommandList,
    signature: &ID3D12CommandSignature,
    records: u32,
    args: &ID3D12Resource,
    at: u64,
) {
    if !on() {
        return;
    }
    record(Entry {
        kind: "indirect",
        list: raw(list),
        seq: 0,
        dst: raw(signature),
        src: raw(args),
        src_at: at,
        size: u64::from(records),
        ..EMPTY
    });
}

/// A title texture was released while a list not yet reset named its host
/// copy (`crate::resource`'s line of that name, which fires for the first
/// of these and every power of two after): the release a recorded list may
/// still name, which is one way a list comes not to close. Counted for the
/// dump, with the trace's number at the time.
pub(crate) fn released_while_named() {
    if !on() {
        return;
    }
    RELEASED.fetch_add(1, Ordering::Relaxed);
    // The greatest, not the last one written: two threads' releases can
    // reach their store in the other order.
    RELEASED_AT.fetch_max(SEQ.load(Ordering::Relaxed), Ordering::Relaxed);
}

/// A list's recording began (its reset): what it recorded before is another
/// recording's, and its sums — and what a dump counts as captured — start
/// from the trace's number now.
pub(crate) fn began(list: &ID3D12GraphicsCommandList) {
    if !on() {
        return;
    }
    let list_raw = raw(list);
    let mut ring = RING.lock().unwrap_or_else(|e| e.into_inner());
    let seq = SEQ.load(Ordering::Relaxed);
    if let Some(total) = ring.totals.as_mut().and_then(|sums| sums.get_mut(&list_raw)) {
        *total = Totals { operations: 0, bytes: 0, suspects: 0, from: seq, seen: seq };
    }
}

/// Puts the ring into the log before the failure that asks for it: the
/// failing list's own commands out of it, oldest first (the newest [`SHOWN`]
/// of them), with how many of the list's commands were still there of all it
/// recorded, and how much of the runtime's own release count followed them.
pub(crate) fn dump(list: &ID3D12GraphicsCommandList, frame: u64) {
    if !on() {
        return;
    }
    let list_raw = raw(list);
    let ring = RING.lock().unwrap_or_else(|e| e.into_inner());
    let sums = ring.totals.as_ref().and_then(|sums| sums.get(&list_raw)).copied();
    let (recorded, bytes, suspects, from) =
        sums.map_or((0, 0, 0, 0), |t| (t.operations, t.bytes, t.suspects, t.from));
    // How many of this recording's commands are still in the ring, and the
    // first of them: the boundary of what the dump can be read for.
    let mut captured = 0u64;
    let mut earliest = 0;
    for k in 0..ring.filled {
        let entry = &ring.entries[(ring.next + KEPT - ring.filled + k) % KEPT];
        if entry.list != list_raw || entry.seq < from {
            continue;
        }
        if captured == 0 {
            earliest = entry.seq;
        }
        captured += 1;
    }
    let missing = recorded.saturating_sub(captured);
    // Its sums were the ones let go for [`LISTS`]: `recorded` is nothing to
    // read, and `complete` cannot be told (only that it is not `yes`).
    let sums_lost = sums.is_none() && captured > 0;
    // The newest `SHOWN` of them: a failure is read for what came last.
    let skip = captured.saturating_sub(SHOWN as u64);
    let mut block = String::with_capacity(SHOWN * 96 + 128);
    let mut seen = 0u64;
    for k in 0..ring.filled {
        let entry = &ring.entries[(ring.next + KEPT - ring.filled + k) % KEPT];
        if entry.list != list_raw || entry.seq < from {
            continue;
        }
        seen += 1;
        if seen > skip {
            write_entry(&mut block, entry);
        }
    }
    drop(ring);
    tracing::error!(
        list = format_args!("{list_raw:#x}"),
        frame,
        kept = KEPT,
        recorded,
        captured,
        complete = if captured == recorded { "yes" } else { "no" },
        missing,
        sums_lost,
        earliest,
        bytes,
        suspects,
        released_while_named = RELEASED.load(Ordering::Relaxed),
        released_at = RELEASED_AT.load(Ordering::Relaxed),
        "a host command list did not close: the last commands it recorded that the ring still holds, oldest first (VICTORY_LIST_TRACE=1)\n{}",
        block.trim_end()
    );
}

/// One line of [`dump`]: `#seq kind ...`, marked when the command does not
/// hold up against the resources' own descriptions.
fn write_entry(out: &mut String, entry: &Entry) {
    match entry.kind {
        "copy_buffer" => {
            let _ = write!(
                out,
                "#{} copy_buffer dst={:#x}+{:#x} src={:#x}+{:#x} size={:#x}",
                entry.seq, entry.dst, entry.dst_at, entry.src, entry.src_at, entry.size
            );
        }
        "copy_texture" => {
            let (x, y) = ((entry.dst_at & 0xffff_ffff) as u32, (entry.dst_at >> 32) as u32);
            let sub = if entry.subresource == u32::MAX {
                // A buffer's footprint, not a subresource.
                "-".to_owned()
            } else {
                entry.subresource.to_string()
            };
            let _ = write!(
                out,
                "#{} copy_texture dst={:#x} at=({x},{y},{}) src={:#x} sub={sub}",
                entry.seq, entry.dst, entry.at_z, entry.src
            );
        }
        "copy_resource" => {
            let _ = write!(out, "#{} copy_resource dst={:#x} src={:#x}", entry.seq, entry.dst, entry.src);
        }
        "resolve" => {
            let _ = write!(
                out,
                "#{} resolve dst={:#x} sub={} src={:#x} sub={}",
                entry.seq, entry.dst, entry.subresource, entry.src, entry.src_at
            );
        }
        "resolve_queries" => {
            let _ = write!(
                out,
                "#{} resolve_queries heap={:#x} type={} at={} count={} into={:#x}",
                entry.seq, entry.src, entry.subresource, entry.src_at, entry.size, entry.dst
            );
        }
        "end_query" => {
            let _ = write!(
                out,
                "#{} end_query heap={:#x} type={} at={}",
                entry.seq, entry.dst, entry.subresource, entry.dst_at
            );
        }
        "indirect" => {
            let _ = write!(
                out,
                "#{} indirect signature={:#x} records={} arguments={:#x}+{:#x}",
                entry.seq, entry.dst, entry.size, entry.src, entry.src_at
            );
        }
        "other" => {
            let _ = write!(out, "#{} other (the recording began)", entry.seq);
        }
        _ => {
            let _ = write!(out, "#{} (empty)", entry.seq);
        }
    }
    if entry.flags & SUSPECT != 0 {
        out.push_str(" SUSPECT");
    }
    out.push('\n');
}

/// Warns of a command that does not hold up, once per call site: the first
/// one's numbers are what a run is read for, and the ring keeps them all.
fn warn(site: &'static str, numbers: std::fmt::Arguments, what: &'static str) {
    static SAID: Mutex<Vec<&'static str>> = Mutex::new(Vec::new());
    let mut said = SAID.lock().unwrap_or_else(|e| e.into_inner());
    if said.contains(&site) {
        return;
    }
    said.push(site);
    drop(said);
    tracing::warn!(site, numbers = %numbers, "{what}");
}

/// Puts one command in the ring, and its numbers in its list's sums.
fn record(mut entry: Entry) {
    entry.seq = SEQ.fetch_add(1, Ordering::Relaxed);
    let mut ring = RING.lock().unwrap_or_else(|e| e.into_inner());
    let slot = ring.next;
    ring.entries[slot] = entry;
    ring.next = (slot + 1) % KEPT;
    ring.filled = (ring.filled + 1).min(KEPT);
    let copied = if entry.kind == "copy_buffer" { entry.size } else { 0 };
    let totals = ring.totals.get_or_insert_with(HashMap::new);
    if !totals.contains_key(&entry.list) && totals.len() >= LISTS {
        // Let go of the list that has gone longest without recording. Every
        // list still recording was seen more recently than that one, so its
        // sums stay: the count a dump reads for the list that fails is the
        // count of all its commands.
        if let Some((&oldest, _)) = totals.iter().min_by_key(|(_, t)| t.seen) {
            totals.remove(&oldest);
        }
    }
    // Its first command since it was made: where its recording begins
    // ([`began`] moves that on at each reset).
    let total = totals.entry(entry.list).or_insert(Totals {
        operations: 0,
        bytes: 0,
        suspects: 0,
        from: entry.seq,
        seen: entry.seq,
    });
    total.operations += 1;
    total.bytes += copied;
    if entry.flags & SUSPECT != 0 {
        total.suspects += 1;
    }
    total.seen = entry.seq;
}

/// The bytes a buffer holds, if it is one: a copy's range is checked
/// against it. A texture's length is not a copy's (a footprint is), so
/// `None`.
fn buffer_len(resource: &ID3D12Resource) -> Option<u64> {
    // SAFETY: a live resource and a plain read of its description.
    let desc = unsafe { resource.GetDesc() };
    (desc.Dimension == D3D12_RESOURCE_DIMENSION_BUFFER).then_some(desc.Width)
}

/// How many subresources a texture has, if it is one. (A planar format's
/// planes are left out: none of the copies here name one.)
fn subresources(resource: &ID3D12Resource) -> Option<u32> {
    // SAFETY: a live resource and a plain read of its description.
    let desc = unsafe { resource.GetDesc() };
    (desc.Dimension != D3D12_RESOURCE_DIMENSION_BUFFER)
        .then(|| u32::from(desc.MipLevels) * u32::from(desc.DepthOrArraySize))
}

/// Whether two resources have the same shape, as a whole copy needs.
fn same_shape(a: &ID3D12Resource, b: &ID3D12Resource) -> bool {
    // SAFETY: live resources and plain reads of their descriptions.
    let (a, b) = unsafe { (a.GetDesc(), b.GetDesc()) };
    a.Dimension == b.Dimension
        && a.Width == b.Width
        && a.Height == b.Height
        && a.DepthOrArraySize == b.DepthOrArraySize
        && a.MipLevels == b.MipLevels
        && a.Format == b.Format
        && a.SampleDesc.Count == b.SampleDesc.Count
}

/// A resource's description, as [`copy_resource`]'s warning writes it out.
fn shape(resource: &ID3D12Resource) -> String {
    // SAFETY: a live resource and a plain read of its description.
    let d = unsafe { resource.GetDesc() };
    format!(
        "Dimension={} Width={} Height={} DepthOrArraySize={} MipLevels={} Format.0={} \
         SampleDesc.Count={} Alignment={}",
        d.Dimension.0,
        d.Width,
        d.Height,
        d.DepthOrArraySize,
        d.MipLevels,
        d.Format.0,
        d.SampleDesc.Count,
        d.Alignment
    )
}

/// The fields [`same_shape`] finds unlike, named as the warning names them
/// (`Width,MipLevels`); empty when it finds none, which cannot happen where
/// the warning is written. `Alignment` is written out with the
/// descriptions but is not one of these: a whole copy need not match it,
/// and [`same_shape`] does not ask it.
fn differing(a: &ID3D12Resource, b: &ID3D12Resource) -> String {
    // SAFETY: live resources and plain reads of their descriptions.
    let (a, b) = unsafe { (a.GetDesc(), b.GetDesc()) };
    let mut fields: Vec<&'static str> = Vec::new();
    if a.Dimension != b.Dimension {
        fields.push("Dimension");
    }
    if a.Width != b.Width {
        fields.push("Width");
    }
    if a.Height != b.Height {
        fields.push("Height");
    }
    if a.DepthOrArraySize != b.DepthOrArraySize {
        fields.push("DepthOrArraySize");
    }
    if a.MipLevels != b.MipLevels {
        fields.push("MipLevels");
    }
    if a.Format != b.Format {
        fields.push("Format.0");
    }
    if a.SampleDesc.Count != b.SampleDesc.Count {
        fields.push("SampleDesc.Count");
    }
    fields.join(",")
}
