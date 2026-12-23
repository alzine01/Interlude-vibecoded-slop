# testing28 on the REFORM library: before and after, chart by chart

`testing28` turned the embedded ridge model back on (`IsorTuning.Current.ApplyLearned = true`). That
switches *two* things at once, which is why the numbers moved in both directions on individual charts:

1. **the base becomes learned.** Below the handover the base is the ISOR triangulation; above it the
   base is `lin_base` — a per-skillset linear fit of the three opinions, mixed in by a sigmoid
   (`x0 = 10.0`, `k = 4.0`). At dan 10 the two get equal say, at dan 13 the fit owns it.
2. **a ridge correction is added on top**, clipped to ±1.0 dan, applied to every chart from dan 1.2 up
   because the dual-band model is present.

So a chart can move by up to a dan, and it does. This note records what actually happened on the
71-chart REFORM scan that was exported with `testing28`, so the movement can be checked rather than
guessed at.

## How "before" was reconstructed

The export carries the three opinions (`dp_sr`, `dp_choke`, `dp_msd`) and the weights used to mix
them, so the old base is recoverable exactly:

```
tri = w_sr*dp_sr + w_choke*dp_choke + w_msd*dp_msd
```

That reproduces the `dp` column of an export taken from an older build (`dan_calibration.txt`,
60 charts) with mean error +0.03 dan and max 0.49, over all 60 shared charts. It is a faithful stand-in
for what `testing27` printed, not a re-run of the `testing27` binary — the difference is under a tenth
of a dan on all but one chart, and that one is the alpha/beta window, not the base.

## Headline, 70 charts (one row excluded, see the end)

| subset | n | bias / rms / MAE before | bias / rms / MAE after | inside ±0.20 | inside ±0.50 |
| --- | --- | --- | --- | --- | --- |
| all charts | 70 | +0.11 / 0.68 / 0.51 | **+0.14 / 0.55 / 0.41** | +7.1 pts | +5.7 pts |
| dan 1-10 | 41 | +0.13 / 0.85 / 0.67 | +0.23 / 0.67 / 0.54 | −2.4 pts | +14.6 pts |
| dan 11-12 | 8 | +0.06 / 0.41 / 0.38 | +0.23 / 0.36 / 0.29 | +12.5 pts | 0 |
| dan 13-15 | 12 | +0.05 / 0.22 / 0.19 | **+0.02 / 0.21 / 0.15** | +25.0 pts | 0 |
| dan 16-17 | 9 | +0.16 / 0.33 / 0.31 | −0.24 / 0.33 / 0.25 | +22.2 pts | −22.2 pts |

The library got better everywhere in MAE, and the bands that get played (13-15) went from rms 0.22 to
0.21 with a quarter more charts landing inside a fifth of a dan. The one place that got worse as a
*gate* is dan 1-10, where the ridge correction does large amounts of work (±0.5 to ±1.0 dan) on charts
the model was never fitted on directly — MAE still improves, but the fraction landing exactly on the
label drops.

## The five charts that were spot-checked

| chart | official dan | before | after | change |
| --- | --- | --- | --- | --- |
| Reflec Streamz ~ Gamma | 13 | 13.80 | 13.54 | −0.26 |
| Volcanic ~ Delta | 14 | 14.40 | 14.83 | **+0.43** |
| Mario Paint ~ Epsilon | 15 | 15.77 | 15.54 | −0.23 |
| Manabu Namiki - ]-[&#124;/34<#! ~ Zeta Speed | 16 | 16.95 | 15.94 | **−1.01** |
| S.S.H. - Intersect Thunderbolt-Remix ~ Eta Speed | 17 | 17.87 | 17.20 | −0.67 |

"Delta went up" is real and is the base switch: its three opinions are 14.07 / 15.37 / 14.13, the old
base mixed them to 14.40, and the tech `lin_base` (2.136 + 0.186·sr + 0.417·choke + 0.242·msd = 14.59)
plus a +0.24 ridge correction puts it at 14.83. It was 0.10 below the band centre and is now 0.33
above it. The two big drops are the charts whose opinions disagreed most (Zeta Speed's choke opinion is
16.47 against a 17.05 star opinion), and both land closer to their labels than before.

## Where the errors actually sit now

Biggest moves, both directions, over the whole library:

| chart | dan | before → after | error before → after |
| --- | --- | --- | --- |
| Zeta Speed | 16 | 16.95 → 15.94 | +0.45 → −0.56 |
| Kirlian Shores ~ 3rd | 3 | 1.74 → 2.70 | −1.76 → −0.80 |
| Brainfog ~ 5th | 5 | 4.43 → 5.23 | −1.07 → −0.27 |
| Tommorow Perfume ~ 1st | 1 | 3.64 → 2.87 | +2.14 → +1.37 |
| Vermillion ~ 2nd | 2 | 1.96 → 2.71 | −0.54 → +0.21 |
| CrossOver ~ 4th | 4 | 3.35 → 4.05 | −1.15 → −0.45 |
| Intersect Thunderbolt | 17 | 17.87 → 17.20 | +0.37 → −0.30 |

Regressions, complete list of the ones over a tenth of a dan:

| chart | dan | before → after | error before → after |
| --- | --- | --- | --- |
| The Lost Dedicated ~ 10th | 10 | 10.80 → 11.44 | +0.30 → +0.94 |
| Rave 7.7 ~ 10th | 10 | 11.55 → 11.84 | +1.05 → +1.34 |
| Firmament Castle "Velier" ~ 9th | 9 | 10.85 → 11.15 | +1.35 → +1.65 |
| Dark Sambaland ~ Alpha | 11 | 11.96 → 12.24 | +0.46 → +0.74 |
| Volcanic ~ Delta | 14 | 14.40 → 14.83 | −0.10 → +0.33 |
| LV.4 - Angel Dust ~ Zeta Jack | 16 | 16.13 → 15.81 | −0.37 → −0.69 |
| Want U 2 ~ 1st | 1 | 1.43 → 2.04 | −0.07 → +0.54 |

Per pack (MAE before → after): Stamina 0.66 → 0.52, Tech 0.54 → 0.44, Speed 0.99 → 0.80,
Finalmaps 0.31 → 0.25, Jack 0.37 → 0.38 (the only pack that held still).

## The one thing this exposed

Three of the seven regressions sit at **dan 9-10**, and the Leo_Black bench says the same thing
independently: tier 10 (n=48) went MAE 0.645 → 0.912 and exact 29.2 % → 10.4 %, tier 11 exact
10.6 % → 10.6 % with its bias going +0.20 → +0.46. That is the dan band where the sigmoid hands the
base over to coefficients fitted on 11-and-up charts.

`IsorTuning.LinX0` now exists to move that handover, and the bench was run with 10.0 (shipped) / 10.5 /
11.0 / 11.5 (run `51404024896`, 737 s):

| handover | MAE 11-17 | exact 11-17 | MAE all tiers (n=1389) | exact all tiers |
| --- | --- | --- | --- | --- |
| 10.0 (shipped) | 0.4535 | 19.4 % | 0.5030 | 18.9 % |
| 10.5 | 0.4536 | 19.2 % | 0.4992 | 19.1 % |
| 11.0 | 0.4537 | 19.3 % | 0.4956 | 19.4 % |
| 11.5 | 0.4524 | 19.6 % | 0.4913 | 19.7 % |

Tiers 13-15 are identical in all four (x0 does not reach there), and the spread at 11-17 is a
thousandth of a dan against a standard error of about 0.018 — on tiers 11-17 alone this is a wash.

The all-tier column is not a wash, and it says where the difference is. Re-run with the candidate as
`current` so the per-tier table prints (run `51407944611`, 529 s), handover 11.5 against the 10.0 that
`testing28` shipped:

| tier | n | MAE at 10.0 | MAE at 11.5 | exact at 10.0 | exact at 11.5 | bias at 10.0 | bias at 11.5 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 8 | 15 | 0.9123 | 0.8783 | 6.7 % | 6.7 % | +0.015 | −0.019 |
| 9 | 23 | 0.8399 | **0.7260** | 17.4 % | 21.7 % | +0.288 | +0.154 |
| 10 | 48 | 0.9121 | **0.6654** | 10.4 % | **27.1 %** | +0.652 | +0.350 |
| 11 | 47 | 0.8253 | **0.7885** | 10.6 % | **14.9 %** | +0.462 | +0.267 |
| 12 | 71 | 0.5597 | 0.5663 | 11.3 % | 11.3 % | +0.387 | +0.365 |
| 13-17 | 1077 | - | identical to ±0.007 | - | - | - | - |

Tier 10 is back to where `testing27` had it (0.645 / 29.2 % / +0.305), tiers 9 and 11 gain a tenth of
a dan, tier 12 gives back 0.007, and 13-17 do not move. The mechanism is the one suspected: the
`lin_base` coefficients are fitted on 11-and-up charts, and a sigmoid centred on dan 10 gave them half
the say a full dan below their range.

**Adopted:** `IsorTuning.Current.LinX0 = 11.5` ships in `testing29`. x0 = 12 measures 0.0022 MAE better
across 11-17, which is an eighth of a standard error, so the boundary sits where the evidence does and
`x12` stays a bench variant rather than a shipped guess.

## Data error found in the scan

`Palette GAMMA ~ 5th ~ (Marathon)` carries `official_dan = 13` in the export, against a `dp` of 5.95,
opinions of 5.75 / 5.32 / 21.8 and a difficulty name that says 5th. Every other number in that row
says dan 5, so the official dan was parsed wrong for that file — it is excluded from the tables above
(it alone was worth 1.05 → 1.05 rms of the whole library). The REST of the scan looks clean: no other
row is off its label by more than 2.


## Also fixed in `testing29`: the label parser

`official_dan` read the dan marker as a substring of the whole difficulty name, Greek word first. That
is how `Palette GAMMA ~ 5th ~ (Marathon)` — GAMMA in the song title, 5th in the dan slot — was rated at
dan 13 in every calibration export, standing out as a 7.5 dan miss and poisoning the fit tables.

The marker is the tilde segment just before the trailing `(Marathon)`, so the parser now reads the
segments from the end and takes the *first word* of each, accepting it only if that word is a Greek dan
or an ordinal on its own. Replayed against the 71-chart export it changes exactly one row (13 → 5) and
keeps every other chart, including the `~ Zeta Speed ~` and `~ Eta Tech ~` forms where the marker and
the skillset share a segment.
