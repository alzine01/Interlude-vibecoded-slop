# Why our numbers don't equal benchmark.leoblack.top's

Two separate things get confused under "same results as the benchmark": *accuracy* (how close to the
labels) and *identity* (the same number per chart). Only the second is impossible, and this is what
the difference is made of.

## First, a bug in our own harness

Until `testing44` the benchmark fed the model `interlude/src/Resources/DanCalc/msd.exe`. That file is
byte-identical to DanOverlay's `tools/bin/msd.exe` - an older MinaCalc. The game takes MSD from the
v527 bridge (`minacalc-rs 527.1`), and so does every tool in the benchmark's results folder. Every
number quoted before this point described a pipeline the game never runs.

With the bench pointed at `msd527.exe` (run `52003759855`, tiers 11-17, 1181 charts):

| configuration | MAE | exact ±0.20 | close ±0.50 | tier | bias |
| --- | --- | --- | --- | --- | --- |
| `current` (our tuned engine) | 0.2266 | 58.1 % | 92.2 % | 74.3 % | +0.071 |
| `danoverlay` (upstream 3.3, now the default) | 0.4771 | 19.6 % | 56.7 % | 67.6 % | +0.397 |
| DanOverlay's own `results/ISOR.csv` | 0.2221 | 56.9 % | 84.4 % | 67.5 % | -0.026 |

Our tuned engine matches their tool at ±0.20 and beats it on whole-tier agreement. The upstream
config, on our features, does not - which is the subject of the rest of this page.

## What "same results" would require

`Isor.fs` is their model. Their `got` and ours correlate at **0.988** across the 1131 shared 11-17
charts, with a least-squares fit of `ours = 1.041 * theirs - 0.179`: the ranking is nearly identical
and the level axis is stretched ~4 %. The model is not the difference; the *features handed to it*
are. Ours come from `Features.extract` (our SR, choke, entropy, jack density, MSD at a 93 % goal,
ours); theirs from their extractor. A 4 % difference on the level-carrying columns is enough to move
the output by 0.4 dan at tier 14 and by 0.7 at tier 17.

Their engine has one more thing we don't: it was *fitted* on their own extractor's output, so any
systematic difference between the two extractors is baked into their coefficients and our copy of
them inherits it. That is exactly what `Boost` exists to cancel - it is fitted on our features, and
with it the same charts score 58.1 % against their 56.9 %.

## The headline number is a different metric

`results/ISOR.csv` gives, on its own 1131 rows at tiers 11-17:

| tolerance | rate |
| --- | --- |
| ±0.20 | **56.9 %** |
| ±0.30 | 72.6 % |
| ±0.40 | 84.4 % |
| ±0.50 | 93.3 % |

The "71.89 % ±0.20" the project advertises is not reproducible from the file it publishes: 56.9 % is
the ±0.20 figure, and 72.6 % is what ±0.30 gives. Any comparison against the headline is comparing
two different tolerances.

## What is left to do

`current`'s 58.1 % is with a boost layer fitted against the *old* msd.exe features. Refitting it on
the v527 feature dump should recover the gap - the same recipe that produced 68.8 % on the wrong MSD
- and then the honest number goes next to their 56.9 % on the same pipeline.
