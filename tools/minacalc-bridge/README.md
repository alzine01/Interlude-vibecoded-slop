# Interlude MinaCalc bridge

This small Rust process wraps MinaCalc v527 MSD for Interlude. It accepts one JSON request per stdin line and emits one JSON result per line. Interlude looks for the executable in `interlude/src/bin/Debug/net9.0/MinaCalc/` (or next to the published game under `MinaCalc/`).

## Build on Windows

Install Rust (rustup), Visual Studio Build Tools with the C++ workload, and LLVM/Clang (needed by bindgen). In PowerShell from this directory:

```powershell
cargo build --release
New-Item -ItemType Directory -Force ..\..\interlude\src\bin\Debug\net9.0\MinaCalc | Out-Null
Copy-Item target\release\interlude-minacalc-bridge.exe ..\..\interlude\src\bin\Debug\net9.0\MinaCalc\
```

Then run the game from the repository using `./scripts/yavsrg.sh run` (Git Bash). For publishing, copy the matching bridge executable into the distribution's `MinaCalc` subfolder. A bridge must be built separately for each OS and architecture.

Supported key counts are 4, 6, and 7. The bridge computes `CalcMode::Msd`; it does not replace Interlude's own rating or Dan estimate.
