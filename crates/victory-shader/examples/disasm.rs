//! Print the console (GFX10) instructions of a shader container.
//!
//!     cargo run --release -p victory-shader --example disasm -- <file.cdxil> [filter]
//!
//! One line per instruction in offset order, `hexoff  name  words...`, then
//! the operand fields the translator compares. `filter` keeps only the
//! instructions whose name contains it; offsets are unchanged, so the calls
//! around one can be looked up by offset.

use victory_shader::gfx10::{Fields, decode};
use victory_shader::{Container, FourCC};

fn main() {
    let mut args = std::env::args().skip(1);
    let Some(path) = args.next() else {
        eprintln!("usage: disasm <file.cdxil> [filter]");
        std::process::exit(64);
    };
    let filter = args.next();
    let bytes = match std::fs::read(&path) {
        Ok(bytes) => bytes,
        Err(e) => fail(format!("cannot read {path}: {e}")),
    };
    let container = match Container::parse(&bytes) {
        Ok(c) => c,
        Err(e) => fail(format!("{path}: {e}")),
    };
    let part = container
        .part(FourCC::DXIL)
        .or_else(|| container.part(FourCC::ACCC));
    let Some(part) = part else {
        fail(format!("{path}: no DXIL or ACCC part"));
    };
    let programs = match victory_shader::native_programs(part.data) {
        Ok(p) => p,
        Err(e) => fail(format!("{path}: {e}")),
    };
    if programs.is_empty() {
        fail(format!("{path}: no native GFX10 program in the container"));
    }
    for p in &programs {
        let Ok(code) = decode(&p.code) else {
            fail(format!("{path}: {:?} code does not decode", p.stage));
        };
        let width = if p.wave64 { "wave64" } else { "wave32" };
        println!(
            "# {:?} {width} {} bytes {} instructions",
            p.stage,
            p.code.len(),
            code.len()
        );
        for inst in &code {
            let name = inst.name().unwrap_or("?");
            if let Some(filter) = &filter
                && !name.contains(filter.as_str())
            {
                continue;
            }
            let words: Vec<String> = inst.words.iter().map(|w| format!("{w:08x}")).collect();
            println!("{:04x}  {name}  {}", inst.offset, words.join(" "));
            if let Fields::Valu(v) = inst.fields(p.wave64) {
                let src: Vec<String> = v.src.iter().map(ToString::to_string).collect();
                let dst = v.dst.map(|d| d.to_string()).unwrap_or_else(|| "-".into());
                print!(
                    "        dst={dst} opsel={} opsel_hi={} neg={} abs={} omod={} clamp={} src=[{}]",
                    v.opsel,
                    v.opsel_hi,
                    v.neg,
                    v.abs,
                    v.omod,
                    v.clamp as u8,
                    src.join(", ")
                );
                if let Some(s) = &v.sdwa {
                    print!(" sdwa_src_sel=[{},{}]", s.src_sel[0], s.src_sel[1]);
                }
                println!();
            }
        }
    }
}

fn fail(message: String) -> ! {
    eprintln!("{message}");
    std::process::exit(1);
}
