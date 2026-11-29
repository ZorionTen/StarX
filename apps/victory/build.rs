//! victory.exe exports `D3D12SDKVersion` and `D3D12SDKPath` (main.rs): Windows'
//! Direct3D 12 reads them from the process's executable to load Microsoft's
//! newer runtime from `D3D12\` beside it. An executable exports nothing by
//! itself, so the linker is told to.
//!
//! Direct3D 12 reads `D3D12SDKVersion` when `d3d12.dll` is loaded. Imported the
//! usual way, it is loaded before `main` runs, so the version `main` sets from
//! the `D3D12` folder (or Windows' own, without one) came too late and every
//! start asked for 614. Loaded on its first use instead, it reads that version.
//!
//! `/EXPORT:` and `/DELAYLOAD:` are MSVC's. A GNU linker takes the same two
//! names from a module definition file, and exporting them there also keeps
//! them from `--gc-sections`; without it the executable's export directory is
//! empty, Windows never sees a version, and every start asks its own Direct3D
//! 12 for shader model 6.6 — which Windows 10's stops at 6.5, so the game is
//! refused before a frame is drawn. `d3d12.dll` is imported the usual way
//! there: loaded before `main`, it reads the 614 the static starts with, which
//! is the version the `D3D12` folder holds.
fn main() {
    // The executable's icon: `zx.ico` beside this build script (ZX.exe
    // was `victory.exe`). `winresource` shells out to `rc` on MSVC and
    // `windres` on the GNU cross toolchain.
    #[cfg(target_env = "msvc")]
    {
        let mut res = winresource::WindowsResource::new();
        res.set_icon("zx.ico");
        if let Err(err) = res.compile() {
            eprintln!("the icon resource was not embedded: {err}");
        }
    }
    #[cfg(not(target_env = "msvc"))]
    {
        if let Some(windres) = ["x86_64-w64-mingw32-windres", "windres"]
            .iter()
            .find(|w| std::process::Command::new(w).arg("--version").status().is_ok())
        {
            let out = std::env::var("OUT_DIR").expect("cargo sets OUT_DIR");
            let rc = std::path::Path::new(&out).join("zx.rc");
            std::fs::write(&rc, "1 ICON \"zx.ico\"\n").expect("the resource script is written");
            let obj = std::path::Path::new(&out).join("zx.res.o");
            let status = std::process::Command::new(windres)
                .args([
                    "--input",
                    rc.to_str().expect("the path is unicode"),
                    "--output",
                    obj.to_str().expect("the path is unicode"),
                    "--target=pe-x86-64",
                ])
                .status()
                .expect("windres runs");
            if status.success() {
                println!("cargo:rustc-link-arg-bins={}", obj.display());
            } else {
                eprintln!("the icon resource was not compiled (windres failed)");
            }
        } else {
            eprintln!("the icon resource was not embedded (no windres on PATH)");
        }
        // The windres step needs the icon found relative to the crate root.
        println!("cargo:rerun-if-changed=zx.ico");
    }
    match std::env::var("CARGO_CFG_TARGET_ENV").as_deref() {
        Ok("msvc") => {
            println!("cargo:rustc-link-arg-bins=/EXPORT:D3D12SDKVersion,DATA");
            println!("cargo:rustc-link-arg-bins=/EXPORT:D3D12SDKPath,DATA");
            println!("cargo:rustc-link-arg-bins=/DELAYLOAD:d3d12.dll");
            println!("cargo:rustc-link-arg-bins=delayimp.lib");
        }
        _ => {
            let out = std::env::var("OUT_DIR").expect("cargo sets OUT_DIR");
            let def = std::path::Path::new(&out).join("victory-exports.def");
            std::fs::write(&def, "EXPORTS\nD3D12SDKVersion DATA\nD3D12SDKPath DATA\n")
                .expect("the .def is written into OUT_DIR");
            println!("cargo:rustc-link-arg-bins={}", def.display());
        }
    }
}