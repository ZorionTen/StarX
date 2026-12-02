//! Translate console shaders offline, for comparing two builds' translators.
//!
//! Reads every `*.cdxil` in a directory (as `VICTORY_SHADER_SAVE` wrote them
//! during a run) and writes the translation beside it as `*.offline.dxil`,
//! or reports the error for one that does not translate. Nothing is executed
//! and no game or GPU is involved: the same console bytes go in, so any
//! difference in the output is a difference between the two translators.
//!
//!     cargo run --release -p victory-shader --example translate -- <dir>
//!
//! A hash of each output is printed, so two builds' outputs can be compared
//! with `sort`/`diff` without keeping the binaries.

use std::path::{Path, PathBuf};

fn main() {
    let Some(dir) = std::env::args().nth(1).map(PathBuf::from) else {
        eprintln!("usage: translate <dir with *.cdxil>");
        std::process::exit(64);
    };
    let entries = match std::fs::read_dir(&dir) {
        Ok(entries) => entries,
        Err(e) => {
            eprintln!("cannot read {}: {e}", dir.display());
            std::process::exit(1);
        }
    };
    let (mut done, mut failed) = (0u32, 0u32);
    let mut paths: Vec<PathBuf> = entries.flatten().map(|e| e.path()).collect();
    paths.sort();
    for path in paths {
        if path.extension().and_then(|e| e.to_str()) != Some("cdxil") {
            continue;
        }
        let Ok(container) = std::fs::read(&path) else {
            eprintln!("{}: unreadable", path.display());
            failed += 1;
            continue;
        };
        match victory_shader::emit::translate(&container) {
            Ok(host) => {
                let out = path.with_extension("offline.dxil");
                if let Err(e) = std::fs::write(&out, &host.dxil) {
                    eprintln!("{}: cannot write: {e}", out.display());
                    failed += 1;
                    continue;
                }
                // blake3 is already a dependency of the crate's consumers; a
                // plain FNV is enough here and needs nothing new.
                let mut hash = 0xcbf2_9ce4_8422_2325u64;
                for b in &host.dxil {
                    hash ^= u64::from(*b);
                    hash = hash.wrapping_mul(0x100_0000_01b3);
                }
                println!("{} {:016x} {}", stem(&path), hash, host.dxil.len());
                done += 1;
            }
            Err(e) => {
                println!("{} FAILED {e}", stem(&path));
                failed += 1;
            }
        }
    }
    println!("# {done} translated, {failed} failed, dir={}", dir.display());
}

fn stem(path: &Path) -> String {
    path.file_stem().and_then(|s| s.to_str()).unwrap_or("?").to_owned()
}
