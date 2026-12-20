# Interlude — vibecoded experiment

An experimental personal fork of **[Interlude](https://github.com/YAVSRG/YAVSRG)** (the YAVSRG project),
based on Interlude **0.7.28.9**. It adds a dark UI, Etterna's MinaCalc ratings, and an in-client browser
for osu! and EtternaOnline content that is laid out the way those sites are — cards, pack pages, chart
pages — instead of a bare list.

> **This is not an official Interlude release.** Nothing here is endorsed by YAVSRG, and the fork is
> a one-person experiment: third-party APIs, half-finished screens and bugs included.
> For the real game, use upstream Interlude.

Windows builds are on the [Releases](../../releases) page (playtest builds named `testingN`, most recent
is `testing5`). Source is this repository, branch `interlude-0.7.28.9-ported`.

## What the fork does

### Dark UI

- Near-black, subtly tinted panels replace the classic bright glass ones: menus, buttons, tables, the
  scoreboard and the results screen.
- Your accent colour still drives highlights, buttons and progress bars, and song backgrounds are dimmed
  so text stays readable over them.
- On by default. Toggle it at **Options → System → Dark mode** (the same switch also sits on the
  Gameplay tab), or search "dark" in Options.

### MinaCalc difficulty ratings (MSD + SSR)

- **MSD** — Etterna's MinaCalc v527 rating is shown as a separate difficulty number next to Interlude's
  own star rating in the level select info panel, so the two can be compared directly.
- **Skill breakdown** — the post-play screen gets MinaCalc's per-skill values (stream, jumpstream,
  handstream, stamina, jackspeed, chordjack, technical) plus a score-based **SSR** alongside the native
  rating, dan estimate and combo.
- **No install needed for osu! maps** — the osu! browser fetches a beatmap set's `.osu` files (a few KB
  each, not the audio) and rates them on the fly, so Interlude SR and MinaCalc MSD show up on the beatmap
  page before you download the map itself.
- MSD is a chart rating and works without playing; SSR needs an actual play and is unavailable on
  incomplete or failed plays.
- If the MinaCalc bridge executable is missing, MSD falls back to the bundled `DanCalc/msd.exe`, so the
  label keeps working — SSR still needs the bridge.

### osu! song browser

Under **Options → Library → Import → "Download osu! songs"**. It is a download browser, not a score
importer: it searches mania beatmapsets and installs them into your library.

- **Search page** — osu!-style card grid with cover art, mapper, title/artist, star rating, status
  (ranked/qualified/loved/unranked), keymode and favourites, plus sort by plays, date, difficulty,
  favourites, title or artist. Searching uses the catboy.best mirror; if a half-typed word finds nothing
  there, the query is quietly retried against the fuzzy osu.direct mirror before giving up.
- **Beatmap page** — click any card and you get a full details page: wide banner from the set's cover art,
  metadata block (submitted date, ranked status, community rating, genre, language, source, beatmap packs,
  nominators), mapper tags, and a difficulty list with number of keys, Interlude star rating and
  MinaCalc MSD per difficulty, an estimated dan and the patterns it detected.
- The description from the osu! site is rendered with its line breaks, links and images, and pages with
  long descriptions can be scrolled.
- A **song preview player** streams the official preview (`b.ppy.sh`) at a comfortable volume and can be
  replayed as often as you like.
- **Comments** are read from the osu! API, which needs your own free OAuth client — paste its id and
  secret on the page (stored in `Data/osu-api.json`, public read-only data only).
- Installing downloads the `.osz` through catboy.best, imports it, and the button becomes "Installed";
  downloads show progress and can be cancelled.

### EtternaOnline pack browser

Under **Options → Library → Import → "Download Etterna packs"**. It mirrors the EtternaOnline packs site.

- **Pack list** — banner art filling each card, big title over the art, artist, star range, play count,
  chart count, tag chips, size and a download button, with a search box for finding packs by name
  (results come back ordered by popularity).
- **Pack page** — the pack's banner in a hero, then a two-column grid of the pack's songs (thumb, title,
  artist, "steps by", plays, length, BPM, keymode + MSD badge) next to the pack's play count, song count,
  eight skill ratings, details and tags. A Refresh button retries the ratings if the API misbehaves.
- **Chart page** — click a song for its own page: hero banner, a strip of quick facts (keymode, plays,
  length, BPM range, hardest MSD), the chart list with an MSD badge per chart, the song's artwork, a list
  of other songs from the same pack, the pack's skill bars and details, and angled `Download pack` /
  `Open on EtternaOnline` buttons.
- Downloading a pack fetches its zip from EtternaOnline and converts it into your library (StepMania
  pack conversion), with progress and a cancel option.
- Artwork is `.webp` only, which the engine can't read, so it is decoded through Skia and cached; when a
  pack's main image file is missing, the responsive variant is tried before giving up.
- EtternaOnline leaves unrated charts and unset fields as `null`; those decode as "no rating" instead of
  blanking the page.

### Imports, downloads and previews

- The import queue shows each download's progress and can cancel it — from the queue itself, from an osu!
  beatmap page, from an Etterna pack page, or from a table download in the chart browser.
- The queue panel stays open while the mouse is over it, so cancelling is actually possible.
- Sound effects (like the song preview) can be replayed reliably.

## Where things are

| What | Where |
| --- | --- |
| Download osu! songs | Options → Library → Import → *Download osu! songs* |
| Download Etterna packs | Options → Library → Import → *Download Etterna packs* |
| Dark mode | Options → System → *Dark mode* (default on), also Options → Gameplay |
| Chart MSD | Level select info panel, and per difficulty on osu! beatmap pages |
| SSR + skill breakdown | Post-play score screen sidebar |
| Import queue / cancel | Hover *Import* on the toolbar, or the panel that appears while importing |

## Downloads

Prebuilt Windows x64 zips live in [Releases](../../releases). Each playtest release carries three files:

- `Interlude-win64.zip` — the game, folder contents at the root of the zip.
- `Interlude-win64-MinaCalc.zip` — the same build zipped with its top-level folder, including
  `MinaCalc/interlude-minacalc-bridge.exe` and `DanCalc/msd.exe`.
- `Interlude-source-with-submodules.zip` — the full source (submodules included) at that build.

Either game zip works; both include the MinaCalc bridge. The version string in the corner of the main menu
reads `Interlude 0.7.28.9`.

## Building on Windows

This is a source repository, not a ready-to-run game. Install the prerequisites described in the upstream
build documentation, including Git, the .NET 9 SDK, Rust/Cargo and any required native build tools
(LLVM/Clang is needed to build the MinaCalc bridge).

```bash
git clone --branch interlude-0.7.28.9-ported https://github.com/alzine01/Interlude-vibecoded-slop.git
cd Interlude-vibecoded-slop
git submodule update --init --recursive
```

Build the MinaCalc bridge first — this is what makes MSD and SSR work:

```bash
cargo build --release --manifest-path tools/minacalc-bridge/Cargo.toml
```

Run a development build, or package a Windows x64 release:

```bash
./scripts/yavsrg.sh run
./scripts/yavsrg.sh pack_win_x64
```

The bridge is picked up automatically: debug runs look in `tools/minacalc-bridge/target/release|debug`,
and packaging copies it into `releases/Interlude-win64/MinaCalc/`. Verify the zip contains
`MinaCalc/interlude-minacalc-bridge.exe` next to the game files.

If MSD shows as `MSD --`, the game logs which paths it searched to the game log and to
`%TEMP%\Interlude-MinaCalc.log`. You can also point it at a specific executable with the
`INTERLUDE_MINACALC_BRIDGE` environment variable, or copy the `MinaCalc` folder out of any release zip
next to `Interlude.exe`.

## Known limitations

- **osu! data has no MSD or skill breakdown of its own.** osu! only publishes a star rating, CS (keycount
  for mania), AR and the mode; anything MSD-like on those pages is calculated by this fork from the chart
  itself, and there is no stream/jumpstream/etc. breakdown for osu! maps.
- **EtternaOnline rates difficulty per pack, not per chart.** The pack page's skill values are the pack's
  ratings; the MSD badges on individual songs are the hardest chart's rating, and unrated charts show no
  number at all.
- Everything is fetched from unofficial or third-party services (catboy.best, osu.direct,
  `api.etternaonline.com`, `b.ppy.sh`). They can rate-limit, change shape or go down; the browser retries
  and reports what went wrong rather than pretending it worked.
- Only Windows x64 builds are produced here. Ratings may differ slightly from other sites or Etterna
  depending on chart conversion and calculation inputs.
- The UI is tuned for one person's screen and taste. Rough edges are expected.

## Credits and licensing

Interlude and the upstream YAVSRG project are created by their respective contributors; this fork keeps
their license and attribution files. MinaCalc comes from Etterna and is wrapped by
[minacalc-rs](https://github.com/Kangalioo/minacalc-rs) as `tools/minacalc-bridge`. osu! content and the
osu! API belong to ppy; EtternaOnline content belongs to its maintainers. This fork is not affiliated with
either.

See the licenses included in the source tree for the applicable terms. For upstream documentation,
issues and downloads, visit [YAVSRG/YAVSRG](https://github.com/YAVSRG/YAVSRG).
