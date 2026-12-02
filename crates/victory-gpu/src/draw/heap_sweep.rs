//! Incremental bounding spans for the buffer views of one descriptor heap.
//!
//! Ported from ProjectLeonida/mandy ("Leonida Continued"), feature
//! `LEONIDA_INDEX_HEAP_SPANS` (`crates/leonida-gpu/src/draw/heap_sweep.rs`),
//! a sibling fork of the same upstream. Its pass had walked every live slot's
//! range each pass to make the span of each host copy (~83,000 slots, some
//! 4,400 copies); keeping the spans up to date as the slots change took 1.6 ms
//! off the frame's median and up to 4.8 ms on frames that walked them all
//! (RX 6800). What is saved is the walk over the slots, not the making of the
//! table: the spans are the same either way (see the tests beside this module;
//! `VICTORY_INDEX_HEAP_SPANS=0` keeps the walk).
//!
//! Slots hold compact membership indices into `members`, not ranges, and each
//! live copy owns one reference and its members form a list, so losing a
//! unique endpoint only revisits the slots of that copy. Indices are reused
//! after unlinking.
use super::{PARTS, Span};
use crate::host::ByCopy;

const NONE: u32 = u32::MAX;
// A slot is either vacant (0) or contains a member index plus one. The top
// bit marks a slot that was seen in the part we are currently looking at.
const SEEN: u32 = 1 << 31;

#[derive(Default)]
struct Part {
    slots: Vec<u32>,
    revisiting: bool,
}

#[derive(Clone, Copy)]
struct Member {
    copy: u32,
    previous: u32,
    next: u32,
    from: u64,
    to: u64,
}

struct CopySpan<T> {
    span: Span<T>,
    head: u32,
    low_count: u32,
    high_count: u32,
    dirty: bool,
}

impl<T> CopySpan<T> {
    fn include(&mut self, from: u64, to: u64) {
        if self.dirty {
            return;
        }
        if from < self.span.1 {
            self.span.1 = from;
            self.low_count = 0;
        }
        if self.span.2 < to {
            self.span.2 = to;
            self.high_count = 0;
        }
        self.low_count += u32::from(from == self.span.1);
        self.high_count += u32::from(to == self.span.2);
    }

    fn exclude(&mut self, from: u64, to: u64) {
        if self.dirty {
            return;
        }
        self.low_count -= u32::from(from == self.span.1);
        self.high_count -= u32::from(to == self.span.2);
        self.dirty = self.low_count == 0 || self.high_count == 0;
    }
}

/// Slots contain only compact membership indices. Each live copy owns one
/// reference, and its members form a list so losing a unique endpoint only
/// revisits the slots of that copy. Indices are reused after unlinking.
pub(super) struct IndexedSweep<T> {
    parts: [Part; PARTS],
    /// The parts a round is cut into (`super::pass_round`, `1..=PARTS`):
    /// slot `s` is in part `s % round`, and only the first `round` tables
    /// are used.
    round: u32,
    members: Vec<Member>,
    vacant_members: Vec<u32>,
    copies: Vec<Option<CopySpan<T>>>,
    vacant_copies: Vec<u32>,
    by_copy: ByCopy<u32>,
    views: u32,
}

impl<T> IndexedSweep<T> {
    /// A sweep of `round` parts, `1..=PARTS` by construction
    /// (`super::pass_round` checks it where it is read).
    pub(super) fn new(round: u32) -> Self {
        assert!((1..=PARTS as u32).contains(&round), "a round is 1..=PARTS parts");
        Self {
            parts: std::array::from_fn(|_| Part::default()),
            round,
            members: Vec::new(),
            vacant_members: Vec::new(),
            copies: Vec::new(),
            vacant_copies: Vec::new(),
            by_copy: ByCopy::default(),
            views: 0,
        }
    }
}

impl<T> Default for IndexedSweep<T> {
    fn default() -> Self {
        Self::new(super::pass_round() as u32)
    }
}

impl<T> IndexedSweep<T> {
    pub(super) fn clear(&mut self) {
        for part in &mut self.parts {
            part.slots.clear();
            part.revisiting = false;
        }
        self.members.clear();
        self.vacant_members.clear();
        self.copies.clear();
        self.vacant_copies.clear();
        self.by_copy.clear();
        self.views = 0;
    }

    /// Retain the old memberships until the part is read again. At the end
    /// of the pass, remove precisely the ones that were not seen anew.
    /// `round` must be the sweep's own: the parts name slots by it.
    pub(super) fn forget_part(&mut self, part: u32, round: u32) {
        assert_eq!(round, self.round, "a pass and the sweep disagree on the round");
        let part = &mut self.parts[part as usize];
        if part.revisiting {
            for slot in &mut part.slots {
                *slot &= !SEEN;
            }
        }
        part.revisiting = true;
    }

    pub(super) fn set(&mut self, slot: u32, range: Option<Span<T>>) {
        let (p, at) = (slot as usize % self.round as usize, slot as usize / self.round as usize);
        let mark = if self.parts[p].revisiting { SEEN } else { 0 };
        let old = self.parts[p].slots.get(at).copied().unwrap_or(0) & !SEEN;
        let Some((owner, from, to)) = range else {
            if old != 0 {
                self.parts[p].slots[at] = 0;
                self.unlink(old - 1);
            }
            return;
        };

        if old != 0 {
            let member = &mut self.members[(old - 1) as usize];
            let copy = self.copies[member.copy as usize].as_mut().unwrap();
            if std::sync::Arc::ptr_eq(&copy.span.0, &owner) {
                if (member.from, member.to) != (from, to) {
                    copy.exclude(member.from, member.to);
                    (member.from, member.to) = (from, to);
                    copy.include(from, to);
                }
                self.parts[p].slots[at] = old | mark;
                return;
            }
            self.unlink(old - 1);
        }
        let member = self.link(owner, from, to);
        let slots = &mut self.parts[p].slots;
        if slots.len() <= at {
            slots.resize(at + 1, 0);
        }
        slots[at] = (member + 1) | mark;
    }

    fn link(&mut self, owner: std::sync::Arc<T>, from: u64, to: u64) -> u32 {
        let copies = &mut self.copies;
        let vacant = &mut self.vacant_copies;
        let copy = *self.by_copy.entry(super::copy_key(&owner)).or_insert_with(|| {
            let new = CopySpan {
                span: (owner, u64::MAX, 0),
                head: NONE,
                low_count: 0,
                high_count: 0,
                dirty: false,
            };
            if let Some(id) = vacant.pop() {
                copies[id as usize] = Some(new);
                id
            } else {
                let id = u32::try_from(copies.len()).expect("too many heap buffer copies");
                copies.push(Some(new));
                id
            }
        });
        let span = copies[copy as usize].as_mut().unwrap();
        let node = Member { copy, previous: NONE, next: span.head, from, to };
        let index = if let Some(index) = self.vacant_members.pop() {
            self.members[index as usize] = node;
            index
        } else {
            let index = u32::try_from(self.members.len()).expect("too many heap views");
            assert!(index < SEEN - 1, "too many addressable heap views");
            self.members.push(node);
            index
        };
        if span.head != NONE {
            self.members[span.head as usize].previous = index;
        }
        span.head = index;
        span.include(from, to);
        self.views += 1;
        index
    }

    fn unlink(&mut self, index: u32) {
        let member = self.members[index as usize];
        let slot = &mut self.copies[member.copy as usize];
        let copy = slot.as_mut().unwrap();
        if member.previous == NONE {
            copy.head = member.next;
        } else {
            self.members[member.previous as usize].next = member.next;
        }
        if member.next != NONE {
            self.members[member.next as usize].previous = member.previous;
        }
        if copy.head == NONE {
            self.by_copy.remove(&super::copy_key(&copy.span.0));
            *slot = None;
            self.vacant_copies.push(member.copy);
        } else {
            copy.exclude(member.from, member.to);
        }
        self.vacant_members.push(index);
        self.views -= 1;
    }

    /// Reconstruct the observed slots for a diagnostic switch of backends.
    /// Finish a partially revisited part first so removed views stay absent.
    #[cfg(any(test, feature = "diagnostics"))]
    pub(super) fn take_slots(&mut self, mut visit: impl FnMut(u32, Span<T>)) {
        self.finish();
        let round = self.round as usize;
        for (part_index, part) in self.parts.iter().take(round).enumerate() {
            for (row, &slot) in part.slots.iter().enumerate().filter(|(_, slot)| **slot != 0) {
                let member = &self.members[(slot - 1) as usize];
                let copy = self.copies[member.copy as usize].as_ref().expect("live member has a copy");
                visit((row * round + part_index) as u32, (copy.span.0.clone(), member.from, member.to));
            }
        }
    }

    pub(super) fn finish(&mut self) {
        for p in 0..self.round as usize {
            if !std::mem::take(&mut self.parts[p].revisiting) {
                continue;
            }
            for at in 0..self.parts[p].slots.len() {
                let slot = &mut self.parts[p].slots[at];
                if *slot & SEEN != 0 {
                    *slot &= !SEEN;
                } else if *slot != 0 {
                    let member = std::mem::take(slot) - 1;
                    self.unlink(member);
                }
            }
        }
        for copy in self.copies.iter_mut().flatten() {
            if !copy.dirty {
                continue;
            }
            (copy.span.1, copy.span.2) = (u64::MAX, 0);
            (copy.low_count, copy.high_count, copy.dirty) = (0, 0, false);
            let mut index = copy.head;
            while index != NONE {
                let member = self.members[index as usize];
                copy.include(member.from, member.to);
                index = member.next;
            }
        }
    }

    pub(super) fn views(&self) -> u32 {
        self.views
    }

    pub(super) fn len(&self) -> usize {
        self.by_copy.len()
    }

    pub(super) fn values(&self) -> impl Iterator<Item = &Span<T>> {
        self.copies.iter().flatten().map(|copy| &copy.span)
    }

    /// The slots that show a copy `f` picks. The caller (`crate::shadow::grow`)
    /// wants the slots of windows another took over: every live slot is
    /// looked at here, which is why this is only asked when one was taken
    /// over since the last pass.
    ///
    /// A part the pass is revisiting holds its old memberships until
    /// `finish`, but the legacy store has already dropped the part's slots
    /// (`forget_part`), so they are not offered here: the pass looks at that
    /// part's still-live slots itself.
    pub(super) fn slots_where(&self, f: impl Fn(&std::sync::Arc<T>) -> bool) -> Vec<u32> {
        let mut slots = Vec::new();
        let round = self.round as usize;
        for (part_index, part) in self.parts.iter().take(round).enumerate() {
            if part.revisiting {
                continue;
            }
            for (row, &slot) in part.slots.iter().enumerate() {
                // The mark of a revisited slot is not part of the index.
                let member = slot & !SEEN;
                if member == 0 {
                    continue;
                }
                let member = &self.members[(member - 1) as usize];
                let copy = self.copies[member.copy as usize].as_ref().expect("a live member has a copy");
                if f(&copy.span.0) {
                    slots.push((row * round + part_index) as u32);
                }
            }
        }
        slots.sort_unstable();
        slots
    }

    #[cfg(test)]
    pub(super) fn storage(&self) -> (usize, usize) {
        use std::mem::size_of;
        let vectors = self.parts.iter().map(|p| p.slots.capacity() * size_of::<u32>()).sum::<usize>()
            + self.members.capacity() * size_of::<Member>()
            + self.vacant_members.capacity() * size_of::<u32>()
            + self.copies.capacity() * size_of::<Option<CopySpan<T>>>()
            + self.vacant_copies.capacity() * size_of::<u32>();
        (size_of::<Self>() + vectors, self.by_copy.capacity())
    }
}
