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
use std::fmt::Write as _;

/// How many of the last commands recorded are kept: a frame's worth.
pub(crate) const KEPT: usize = 8192;

/// How many of a list's commands a dump writes out, the newest ones.
const SHOWN: usize = 256;

/// How many lists' sums are kept ([`Ring::totals`]).
const LISTS: usize = 4096;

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

/// The ring, and what each list recorded in all.
struct Ring {
    entries: [Entry; KEPT],
    /// Where the next one goes.
    next: usize,
    /// How many of the slots hold a command (up to [`KEPT`]).
    filled: usize,
    /// `(list, operations, bytes copied, suspects, from)`: the trace's number
    /// when the list's recording began ([`began`]), so a recycled list's
    /// earlier recording is not counted.
    totals: Vec<(usize, u64, u64, u64, u64)>,
}

static RING: Mutex<Ring> = Mutex::new(Ring {
    entries: [EMPTY; KEPT],
    next: 0,
    filled: 0,
    totals: Vec::new(),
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
pub(crate) fn copy_resource(
    site: &'static str,
    list: &ID3D12GraphicsCommandList,
    dst: &ID3D12Resource,
    src: &ID3D12Resource,
) {
    if !on() {
        return;
    }
    let suspect = !same_shape(dst, src);
    if suspect {
        warn(
            site,
            format_args!("dst {:#x} and src {:#x}", raw(dst), raw(src)),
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
    RELEASED_AT.store(SEQ.load(Ordering::Relaxed), Ordering::Relaxed);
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
    if let Some(total) = ring.totals.iter_mut().find(|t| t.0 == list_raw) {
        *total = (list_raw, 0, 0, 0, SEQ.load(Ordering::Relaxed));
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
    let (recorded, bytes, suspects, from) = ring
        .totals
        .iter()
        .find(|t| t.0 == list_raw)
        .map_or((0, 0, 0, 0), |t| (t.1, t.2, t.3, t.4));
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
    let found = ring.totals.iter().position(|t| t.0 == entry.list);
    let at = match found {
        Some(at) => at,
        None => {
            if ring.totals.len() >= LISTS {
                // A run with this many lists in it is not one a trace is
                // read for: the sums start over.
                ring.totals.clear();
            }
            // Its first command since it was made: where its recording
            // begins ([`began`] moves that on at each reset).
            ring.totals.push((entry.list, 0, 0, 0, entry.seq));
            ring.totals.len() - 1
        }
    };
    let total = &mut ring.totals[at];
    total.1 += 1;
    total.2 += copied;
    if entry.flags & SUSPECT != 0 {
        total.3 += 1;
    }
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
