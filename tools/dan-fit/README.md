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

Bench corpus, 1389 labelled charts. `ours` is the shipped pipeline before this layer.

| band | n | ours MAE / within 0.2 | boost MAE / within 0.2 |
|---|---|---|---|
| dan 1-10 | 154 | 0.689 / 16.9 % | **0.595 / 23.4 %** |
| dan 11-12 | 65 | 0.640 / 15.4 % | **0.565 / 32.3 %** |
| dan 13-15 | 946 | 0.421 / 21.2 % | **0.186 / 64.1 %** |
| dan 16-18 | 72 | 0.425 / 25.0 % | **0.307 / 43.1 %** |
| tiers 11-17 | 1181 | 0.436 / 20.7 % | **0.221 / 59.2 %** |
| all | 1389 | 0.465 / 21.0 % | **0.271 / 54.4 %** |

For scale, ISOR's own published numbers on this corpus are 0.2221 / 57.7 % at tiers 11-17 and
0.2130 / 57.9 % at 13-15 — so this layer reaches the same place without porting a 380-feature
extractor.

The bench row labelled `current` is *in-sample* (the shipped model is fitted on all 1389 rows) and
therefore optimistic; `no-boost` is the honest pre-layer row. The numbers above are the estimate to
quote.

## Re-fitting

Any change to the pipeline that moves `got` invalidates the dump: re-run the bench, then this
script, then check the `no-boost`/`current` rows in the same run.
