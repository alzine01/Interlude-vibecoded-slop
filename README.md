Interlude — MinaCalc experiment
An experimental personal fork of YAVSRG / Interlude, based on Interlude 0.7.28.9. This is not an official Interlude release.

What this fork changes
Adds a dark UI. Menus, panels, buttons and scoreboards are drawn in near-black, subtly tinted surfaces, song backgrounds are dimmed, and your accent colour stays on highlights, buttons and progress bars. Dark mode is on by default and can be toggled in Options → System → Dark mode.
Integrates MinaCalc v527 as a separate chart difficulty rating, displayed alongside Interlude’s native difficulty rating.
Adds score-based MinaCalc SSR to the post-play screen.
Adjusts the results layout to separate the native rating, MSD, SSR, Dan estimate, and combo.
Includes source changes ported toward Interlude 0.7.28.9.
The integration is experimental. Ratings may differ slightly from other sites or Etterna depending on chart conversion and calculation inputs. On an incomplete or failed play, SSR may be unavailable; chart MSD is a separate rating and does not depend on completing a play.
If the MinaCalc bridge executable is missing, MSD falls back to the bundled `DanCalc/msd.exe` (the same tool the dan estimate uses), so the MSD label keeps working; SSR still needs the bridge.

Build on Windows
This is a source repository, not a ready-to-run game package. Install the prerequisites described in the upstream build documentation, including Git, the .NET SDK, Rust/Cargo, and any required native build tools.

Clone this branch and initialize its submodules:

Bash

git clone --branch interlude-0.7.28.9-ported https://github.com/alzine01/Interlude-vibecoded-slop.git
cd Interlude-vibecoded-slop
git submodule update --init --recursive
Build the MinaCalc bridge first (this is what makes MSD and SSR work):

Bash

cargo build --release --manifest-path tools/minacalc-bridge/Cargo.toml
Run a development build:

Bash

./scripts/yavsrg.sh run
To package Windows x64:

Bash

./scripts/yavsrg.sh pack_win_x64
The MinaCalc bridge is picked up automatically when it has been built: debug runs look in tools/minacalc-bridge/target/release|debug, and packaging copies publish/MinaCalc into releases/Interlude-win64/MinaCalc/. Verify the final ZIP contains MinaCalc/interlude-minacalc-bridge.exe next to the game files.

If MSD still shows as "MSD --", the game logs which paths it searched to the game log, and to %TEMP%\Interlude-MinaCalc.log. You can also point the game at a specific executable with the INTERLUDE_MINACALC_BRIDGE environment variable, or copy the MinaCalc folder out of any release ZIP next to Interlude.exe.

Credits and licensing
Interlude and the upstream YAVSRG project are created by their respective contributors. This fork retains upstream license and attribution files. MinaCalc is provided through the minacalc-rs project, which wraps Etterna’s MinaCalc calculator. See the licenses included in the source tree for applicable terms.

For upstream project information, issues, and documentation, visit YAVSRG/YAVSRG.
