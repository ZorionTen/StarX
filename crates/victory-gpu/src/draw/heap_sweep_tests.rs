//! Tests of [`IndexedSweep`](super::heap_sweep::IndexedSweep), the spec of its
//! incremental bookkeeping: ported from ProjectLeonida/mandy's
//! `LEONIDA_INDEX_HEAP_SPANS` (`crates/leonida-gpu/src/draw/heap_sweep_tests.rs`).
//! Every test that runs both backends asserts that they report the same spans.
use super::{BufferSweep, Span, SweepState, copy_key};
use std::collections::BTreeMap;
use std::hint::black_box;
use std::mem::{size_of, size_of_val};
use std::sync::Arc;
use std::time::{Duration, Instant};

type Update = (u32, Option<Span<u32>>);

/// The parts of a round, as the pass uses it ([`pass_round`]):
/// `VICTORY_HEAP_ROUND` unless `VICTORY_HEAP_SPREAD=0` fixes it at 16, the
/// modulus of every slot-to-part mapping here.
fn parts() -> usize {
    super::pass_round() as usize
}

fn pass(sweep: &mut SweepState<u32>, operations: impl IntoIterator<Item = Update>) -> (u32, Vec<Span<u32>>) {
    for (slot, range) in operations {
        sweep.set(slot, range);
    }
    let snapshot = sweep.snapshot(0);
    let (copies, views) = snapshot.counts();
    let mut refreshes = Vec::with_capacity(copies);
    snapshot.for_each(|span| refreshes.push(span.clone()));
    assert_eq!(refreshes.len(), copies);
    (views, refreshes)
}

fn ordered(sweep: (u32, Vec<Span<u32>>)) -> (u32, Vec<(usize, u64, u64)>) {
    let mut spans: Vec<_> = sweep.1.iter().map(|(copy, low, high)| (copy_key(copy), *low, *high)).collect();
    spans.sort_unstable();
    (sweep.0, spans)
}

fn oracle(slots: &BTreeMap<u32, Span<u32>>) -> (u32, Vec<(usize, u64, u64)>) {
    let mut joined = BTreeMap::new();
    for (copy, low, high) in slots.values() {
        let span = joined.entry(copy_key(copy)).or_insert((*low, *high));
        (span.0, span.1) = (span.0.min(*low), span.1.max(*high));
    }
    (
        slots.len() as u32,
        joined.into_iter().map(|(key, (low, high))| (key, low, high)).collect(),
    )
}

#[test]
fn index_turns_preserve_changed_revisited_and_absent_slots() {
    let a = std::sync::Arc::new(1);
    let b = std::sync::Arc::new(2);
    let mut sweep = SweepState::new(false);
    let mut expected = BTreeMap::new();
    for slot in 0..130u32 {
        let span = (if slot % 3 == 0 { b.clone() } else { a.clone() }, u64::from(slot), u64::from(slot + 30));
        sweep.set(slot, Some(span.clone()));
        expected.insert(slot, span);
    }
    for indexed in [true, false, true, false] {
        let part = if indexed { 0 } else { (7 % parts()) as u32 };
        sweep.forget_part(part, parts() as u32);
        expected.retain(|slot, _| *slot as usize % parts() != part as usize);
        let new = (b.clone(), 2048, 4096);
        sweep.set(part, Some(new.clone()));
        expected.insert(part, new);
        sweep.change_backend(indexed);
        assert_eq!(ordered(pass(&mut sweep, std::iter::empty())), oracle(&expected));
    }
}

/// The switch's default comes from `VICTORY_INDEX_HEAP_SPANS` (on unless it
/// is `0`). Run in a fresh process with the variable set and
/// `VICTORY_BENCH_EXPECT_HEAP_SWEEP=legacy|indexed`.
#[test]
#[ignore = "run in a fresh process with the sweep switch and expected backend"]
fn indexed_sweep_production_default() {
    let expected = std::env::var("VICTORY_BENCH_EXPECT_HEAP_SWEEP")
        .expect("set VICTORY_BENCH_EXPECT_HEAP_SWEEP to legacy or indexed");
    assert!(
        matches!(expected.as_str(), "legacy" | "indexed"),
        "unknown expected heap sweep backend {expected}"
    );
    let actual = match BufferSweep::default().ranges {
        SweepState::Legacy(_) => "legacy",
        SweepState::Indexed(_) => "indexed",
    };
    assert_eq!(actual, expected.as_str());
    println!("production heap sweep backend={actual}");
}

#[test]
fn indexed_sweep_matches_all_slots_during_rotations_and_recovery() {
    let copies: Vec<_> = (0..32).map(Arc::new).collect();
    let mut sweeps = [SweepState::new(false), SweepState::new(true)];
    let mut slots: BTreeMap<u32, Span<u32>> = BTreeMap::new();
    let mut state = 142u64;
    let mut random = |n: usize| {
        state = state.wrapping_mul(6364136223846793005).wrapping_add(1442695040888963407);
        ((state >> 32) as usize) % n
    };
    for frame in 0..192 {
        if frame % 53 == 0 {
            slots.clear();
            for sweep in &mut sweeps {
                sweep.clear();
            }
        }
        // Some passes rotate twice before the result is taken, including
        // rereading a part whose previous reads have not been published.
        let part = frame % parts();
        let rotations = if frame % 7 == 0 { 2 } else { 1 };
        for _ in 0..rotations {
            slots.retain(|&slot, _| slot as usize % parts() != part);
            for sweep in &mut sweeps {
                sweep.forget_part(part as u32, parts() as u32);
            }
            for turn in 0..160 {
                let slot = if turn < 100 {
                    (random(120) * parts() + part) as u32
                } else {
                    random(9000) as u32
                };
                let range = match random(5) {
                    0 => None,
                    1 => slots.get(&slot).cloned(),
                    2 => slots
                        .get(&slot)
                        .map(|(copy, low, high)| (copy.clone(), low.saturating_sub(2), high + 1)),
                    _ => {
                        let low = random(140) as u64;
                        Some((copies[random(copies.len())].clone(), low, low + random(500) as u64))
                    }
                };
                match &range {
                    Some(range) => {
                        slots.insert(slot, range.clone());
                    }
                    None => {
                        slots.remove(&slot);
                    }
                }
                for sweep in &mut sweeps {
                    sweep.set(slot, range.clone());
                }
            }
        }
        let expected = oracle(&slots);
        for sweep in &mut sweeps {
            assert_eq!(ordered(pass(sweep, [])), expected, "frame={frame}");
            assert_eq!(ordered(pass(sweep, [])), expected, "frame={frame}, unchanged");
        }
    }
    slots.clear();
    for sweep in &mut sweeps {
        sweep.clear();
        assert_eq!(ordered(pass(sweep, [])), (0, Vec::new()));
    }
    assert!(copies.iter().all(|copy| Arc::strong_count(copy) == 1));
}

/// The property that matters for the switch: the same slot churn leaves both
/// backends with the same spans in the same pass, without an oracle between
/// them. (A churn that adds, removes and moves endpoints, rotates parts twice
/// and clears.)
#[test]
fn legacy_and_indexed_report_the_same_spans_on_slot_churn() {
    const COPIES: usize = 24;
    let copies: Vec<_> = (0..COPIES as u32).map(Arc::new).collect();
    let mut sweeps = [SweepState::new(false), SweepState::new(true)];
    let mut state = 0x5eed_u64;
    let mut random = |n: usize| {
        state = state.wrapping_mul(6364136223846793005).wrapping_add(2691344523);
        ((state >> 33) as usize) % n
    };
    for frame in 0..256u32 {
        if frame % 61 == 0 {
            for sweep in &mut sweeps {
                sweep.clear();
            }
        }
        let part = (frame as usize) % parts();
        let rotations = if frame % 11 == 0 { 2 } else { 1 };
        for _ in 0..rotations {
            for sweep in &mut sweeps {
                sweep.forget_part(part as u32, parts() as u32);
            }
            for turn in 0..96 {
                // Mostly slots of the part being revisited, some elsewhere.
                let slot = (random(200) * parts() + part) as u32 + u32::from(turn % 5 == 0) * 7;
                let range = match random(6) {
                    0 => None,
                    1 => {
                        let low = random(400) as u64;
                        Some((copies[random(COPIES)].clone(), low, low + random(64) as u64))
                    }
                    2 => {
                        // A span shrinking inside the old one, and one that
                        // grows past it (the endpoint bookkeeping's hard cases).
                        let low = random(200) as u64;
                        Some((copies[random(COPIES)].clone(), low, low + random(8) as u64))
                    }
                    _ => {
                        let copy = copies[random(COPIES)].clone();
                        let low = random(1000) as u64;
                        Some((copy, low, low + random(2000) as u64))
                    }
                };
                for sweep in &mut sweeps {
                    sweep.set(slot, range.clone());
                }
            }
        }
        let legacy = ordered(pass(&mut sweeps[0], []));
        let indexed = ordered(pass(&mut sweeps[1], []));
        assert_eq!(legacy, indexed, "frame={frame}");
    }
    for sweep in &mut sweeps {
        sweep.clear();
        assert_eq!(ordered(pass(sweep, [])), (0, Vec::new()));
    }
}

#[test]
fn both_backends_find_the_slots_of_a_copy_and_the_forgotten_part_is_not_offered() {
    let a = Arc::new(1u32);
    let b = Arc::new(2u32);
    let mut sweeps = [SweepState::new(false), SweepState::new(true)];
    let (round, part) = (parts() as u32, 3 % parts() as u32);
    let all: Vec<u32> = (0..round * 3).collect();
    for &slot in &all {
        // One part shows only `b`; the rest only `a`.
        let copy = if slot % round == part { b.clone() } else { a.clone() };
        for sweep in &mut sweeps {
            sweep.set(slot, Some((copy.clone(), u64::from(slot), u64::from(slot + 4))));
        }
    }
    let mut of_a: Vec<u32> = all.iter().copied().filter(|&slot| slot % round != part).collect();
    of_a.sort_unstable();
    let of_b: Vec<u32> = all.iter().copied().filter(|&slot| slot % round == part).collect();
    for sweep in &mut sweeps {
        assert_eq!(sweep.slots_where(|copy| Arc::ptr_eq(copy, &a)), of_a);
        assert_eq!(sweep.slots_where(|copy| Arc::ptr_eq(copy, &b)), of_b);
    }
    // The pass revisits that part: its slots are the pass's to look at again,
    // so the takeover path is not offered them by either backend.
    for sweep in &mut sweeps {
        sweep.forget_part(part, parts() as u32);
    }
    for sweep in &mut sweeps {
        assert!(sweep.slots_where(|copy| Arc::ptr_eq(copy, &b)).is_empty());
        assert_eq!(sweep.slots_where(|copy| Arc::ptr_eq(copy, &a)), of_a);
    }
}

/// A slot is revisited exactly once per round for every round the tables
/// hold, and never twice within one: a pass forgets exactly the slots the
/// host gives it (`HostHeap::buffer_slots_of(part, round)`), and the next
/// look at a slot comes when the round comes round again.
#[test]
fn a_slot_is_revisited_once_per_round_and_never_twice_within_one() {
    for round in [1u32, 2, 3, 16, 64] {
        let copy = Arc::new(0u32);
        let slots: Vec<u32> = (0..round * 4 + 1).collect();
        for indexed in [false, true] {
            let mut sweep = SweepState::with_round(indexed, round);
            for &slot in &slots {
                sweep.set(slot, Some((copy.clone(), u64::from(slot), u64::from(slot) + 1)));
            }
            let mut looked: BTreeMap<u32, Vec<u64>> = BTreeMap::new();
            for pass in 0..round as u64 * 3 {
                let part = (pass % u64::from(round)) as u32;
                sweep.forget_part(part, round);
                // The pass's own part: what the takeover path is not offered.
                let expected: Vec<u32> = slots.iter().copied().filter(|slot| slot % round != part).collect();
                assert_eq!(sweep.slots_where(|_| true), expected, "indexed={indexed} round={round} pass={pass}");
                for &slot in slots.iter().filter(|slot| **slot % round == part) {
                    looked.entry(slot).or_default().push(pass);
                    sweep.set(slot, Some((copy.clone(), u64::from(slot), u64::from(slot) + 1)));
                }
                // The pass ends: the part's old memberships are settled.
                let _ = sweep.snapshot(0);
            }
            for &slot in &slots {
                let expected: Vec<u64> = (0..round as u64 * 3)
                    .filter(|pass| (pass % u64::from(round)) as u32 == slot % round)
                    .collect();
                assert_eq!(looked.get(&slot).map(Vec::as_slice).unwrap_or_default(), expected, "indexed={indexed} round={round} slot={slot}");
            }
            assert_eq!(sweep.slots_where(|_| true), slots, "indexed={indexed} round={round}");
        }
    }
}

#[test]
fn indexed_sweep_repairs_tied_extrema_and_drops_the_last_owner() {
    let a = Arc::new(8);
    let b = Arc::new(8); // Equal data is not descriptor copy identity.
    // The slots below are of a round of 16 parts (`VICTORY_HEAP_ROUND`'s
    // default), so 0 and 32 are retrovisited here and 16 too once it is set.
    let mut sweep = SweepState::with_round(true, 16);
    let inspect = |s: &mut SweepState<u32>, views, spans| assert_eq!(ordered(pass(s, [])), (views, spans));
    for (slot, low, high) in [(0, 10, 67), (16, 10, 55), (32, 13, 67), (7, 11, 51)] {
        sweep.set(slot, Some((a.clone(), low, high)));
    }
    inspect(&mut sweep, 4, vec![(copy_key(&a), 10, 67)]);
    sweep.set(0, None);
    inspect(&mut sweep, 3, vec![(copy_key(&a), 10, 67)]);

    sweep.set(16, Some((a.clone(), 12, 60)));
    sweep.set(32, None);
    inspect(&mut sweep, 2, vec![(copy_key(&a), 11, 60)]);

    sweep.forget_part(0, 16);
    sweep.set(16, Some((b.clone(), u64::MAX, u64::MAX)));
    let mut spans = vec![(copy_key(&a), 11, 51), (copy_key(&b), u64::MAX, u64::MAX)];
    spans.sort_unstable();
    inspect(&mut sweep, 2, spans);
    sweep.set(7, None);
    inspect(&mut sweep, 1, vec![(copy_key(&b), u64::MAX, u64::MAX)]);
    assert_eq!(Arc::strong_count(&a), 1);

    // A write can reuse the retired membership indices in a different part.
    sweep.set(999_999, Some((a.clone(), 0, 0)));
    sweep.forget_part(0, 16);
    inspect(&mut sweep, 1, vec![(copy_key(&a), 0, 0)]);
    assert_eq!(Arc::strong_count(&b), 1);
    sweep.clear();
    assert_eq!(Arc::strong_count(&a), 1);
}

struct Fixture {
    name: &'static str,
    domain: usize,
    occupied: usize,
    copies: usize,
    dirty_stride: usize,
    churn: bool,
}

fn timed_frame(sweep: &mut SweepState<u32>, part: u32, updates: &[Update]) -> (Duration, (u32, Vec<Span<u32>>)) {
    let started = Instant::now();
    sweep.forget_part(part, parts() as u32);
    let output = pass(sweep, updates.iter().cloned());
    (started.elapsed(), black_box(output))
}

fn print_storage(fixture: &Fixture, legacy: &SweepState<u32>, indexed: &SweepState<u32>) {
    let SweepState::Legacy(legacy) = legacy else {
        unreachable!()
    };
    let SweepState::Indexed(indexed) = indexed else {
        unreachable!()
    };
    let (index_bytes, hash_capacity) = indexed.storage();
    // (Our legacy backend keeps a slot index and a dense list of live ranges;
    // theirs kept one `Option` per slot and a span table per part.)
    let legacy_bytes = size_of_val(legacy)
        + legacy.index.capacity() * size_of::<u32>()
        + legacy.dense.capacity() * size_of::<(u32, Span<u32>)>();
    let legacy_hash_capacity = 0;
    println!(
        "{} memory: legacy arrays={legacy_bytes} B, part hash capacity={legacy_hash_capacity} entries; indexed arrays={index_bytes} B, copy hash capacity={hash_capacity} entries",
        fixture.name,
    );
}

fn time_fixture(fixture: Fixture) {
    let owners: Vec<_> = (0..fixture.copies as u32).map(Arc::new).collect();
    let mut records: Vec<Update> = (0..fixture.occupied)
        .map(|i| {
            let slot = (i * fixture.domain / fixture.occupied) as u32;
            let owner = if i < fixture.copies {
                i
            } else {
                ((i * 31337) ^ (i >> 4)) % fixture.copies
            };
            let base = (owner as u64) << 20;
            let (low, high) = if i < fixture.copies {
                (base, base + 900_000)
            } else {
                let low = base + 64 + ((i * 373) % 32_000) as u64;
                (low, low + (i % 2048) as u64)
            };
            (slot, Some((owners[owner].clone(), low, high)))
        })
        .collect();

    let mut modes = [SweepState::new(false), SweepState::new(true)];
    let [legacy, indexed] = modes.each_mut();
    let original = pass(legacy, records.iter().cloned());
    let revised = pass(indexed, records.iter().cloned());
    assert_eq!(ordered(original), ordered(revised));
    println!(
        "{}: {} addressable slots, {} live slot records, {} distinct copies",
        fixture.name, fixture.domain, fixture.occupied, fixture.copies,
    );

    // Round zero warms both modes. One measured round per partition gives a
    // full sweep rotation, with each implementation first eight times.
    for frame in 0..=parts() {
        let part = frame % parts();
        let mut updates = Vec::new();
        for (i, (slot, range)) in records.iter_mut().enumerate() {
            let rotated = *slot as usize % parts() == part;
            let anchor = fixture.churn && i < fixture.copies && (i + frame) % 4 == 0;
            if !rotated && !anchor && (i + frame) % fixture.dirty_stride != 0 {
                continue;
            }
            if anchor {
                let next = (i + frame) / 4;
                let base = (i as u64) << 20;
                *range = match next % 3 {
                    0 => None,
                    1 => Some((owners[i].clone(), base + 15_000, base + 32_000)),
                    _ => Some((owners[i].clone(), base, base + 900_000)),
                };
            }
            if rotated && range.is_none() && !anchor {
                continue; // No longer a buffer slot in the rotated part.
            }
            updates.push((*slot, range.clone()));
        }
        let mut times = [Duration::ZERO; 2];
        let mut outputs = [None, None];
        for mode in [frame % 2, 1 - frame % 2] {
            let (took, output) = timed_frame(&mut modes[mode], part as u32, black_box(&updates));
            times[mode] = took;
            outputs[mode] = Some(ordered(output));
        }
        assert_eq!(outputs[0], outputs[1], "{} frame={frame}", fixture.name);
        let (views, spans) = outputs[0].as_ref().unwrap();
        if frame != 0 {
            let bytes: u64 = spans.iter().map(|&(_, from, to)| to - from).sum();
            println!(
                "{} frame={frame:02} updates={} covered_views={views} refreshes={} bytes={bytes} legacy={:.3} ms indexed={:.3} ms",
                fixture.name,
                updates.len(),
                spans.len(),
                times[0].as_secs_f64() * 1e3,
                times[1].as_secs_f64() * 1e3,
            );
        }
    }
    print_storage(&fixture, &modes[0], &modes[1]);
}

#[test]
#[ignore = "synthetic CPU paired timings; run optimized with --ignored --nocapture"]
fn indexed_sweep_paired_bench() {
    for fixture in [
        Fixture {
            name: "sparse-high",
            domain: 975_000,
            occupied: 236_000,
            copies: 4_697,
            dirty_stride: 49,
            churn: false,
        },
        Fixture {
            name: "dense-smaller",
            domain: 78_000,
            occupied: 72_000,
            copies: 4_400,
            dirty_stride: 25,
            churn: false,
        },
        Fixture {
            name: "endpoint-churn",
            domain: 975_000,
            occupied: 236_000,
            copies: 4_697,
            dirty_stride: 47,
            churn: true,
        },
    ] {
        time_fixture(fixture);
    }
}
