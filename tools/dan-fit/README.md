# Fitting the dan boost layer

The ridge contract (`Ridge.feature_vector`) measures plenty and expresses one direction per
feature. The dan-bench corpus says where that is wrong, per chart. `Boost` is the cheapest way to
use it: a 300-tree, depth-3 gradient-boosted model over the *same* 98 features, predicting the
residual between the shipped pipeline and the community label.

```sh
# 1. run the bench (CI does this and commits the dump)
dotnet run -c Release --project tools/dan-bench/DanBench.fsproj -- \
    bench-corpus/charts bench-corpus/data.csv msd.exe dan-bench-results.csv

# 2. fit; writes prelude/src/Calculator/Dan/config/dan_boost_model.json
python3 tools/dan-fit/fit.py
```

`pip install scikit-learn` is the only dependency.

## Cross-validated result (GroupKFold by chart name, 5 folds)

Bench corpus, 1389 labelled charts. The target is the corpus label - the number the benchmark site
prints - because that is what the engine's owner asked for. `ours` is the pipeline with the layer off.

| band | n | within 0.2 ours → boost | MAE ours → boost |
|---|---|---|---|
| dan 13-15 | 946 | 21.1 % → **64.9 %** | 0.421 → **0.184** |
| tiers 11-17 | 1181 | 20.7 % → **60.6 %** | 0.436 → **0.220** |
| dan 1-10 | 154 | 16.9 % → **24.7 %** | 0.689 → **0.592** |

ISOR's own row on the same charts is 0.2221 / 56.9 % at 11-17, so matching the site's numbers does
not require their extractor. The bench row `current` is in-sample and optimistic; `no-boost` is the
honest pre-layer row.

The trade, measured: a band-centre target (`floor(label)+0.5`) scores 76.3 % whole-tier at 11-17 and
80.3 % on a REFORM pack library against 54.9 % for this target, at the cost of sitting ~0.3 dan above
the site's number. Pack libraries name the band floor; the corpus grades inside the band. The comment
block in `fit.py` has the revert.

## Re-fitting

Any change to the pipeline that moves `got` invalidates the dump: re-run the bench, then this
script, then check the `no-boost`/`current` rows in the same run.
