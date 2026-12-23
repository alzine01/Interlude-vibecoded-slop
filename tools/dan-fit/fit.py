"""Fit the dan boost model from the bench feature dump.

    dan-bench (in .github/workflows/dan-bench.yml) writes data/dan-bench-features.csv: one row per
    corpus chart with the engine's own ridge feature vector (`f0..f97`), the label, the pattern and
    the dan the engine produced. This script fits the residual between the engine and the labels.

    python3 tools/dan-fit/fit.py

It needs scikit-learn and numpy. Two things it must keep doing:

  * the fold grouping in the cross-validation is by chart name without the rate suffix, so a 1.3x
    variant is never in the test fold while its base chart is in the training fold. Ungrouped folds
    overstate the result by about 0.01 MAE.
  * `got` in the dump is the pre-boost dan, and the shipped model predicts `label - got`. If the
    dump ever starts carrying post-boost dp, the residual becomes self-referential and the model
    will look better than it is.

import csv,re,json,numpy as np
from sklearn.model_selection import GroupKFold
from sklearn.ensemble import GradientBoostingRegressor as GBR
rows=list(csv.DictReader(open('data/dan-bench-features.csv',newline='',encoding='utf-8-sig')))
fcols=[c for c in rows[0] if c.startswith('f')]
X=np.array([[float(r[c]) for c in fcols] for r in rows])
y=np.array([float(r['expected']) for r in rows]); got=np.array([float(r['got']) for r in rows])
groups=np.array([re.sub(r'[\s_\-]*\[?\d\.\d+x?\]?','',r['name']).lower().strip() for r in rows])
P=dict(max_depth=3,n_estimators=300,learning_rate=0.04,min_samples_leaf=20,subsample=0.8,random_state=7)
# low band check under grouped CV
gkf=GroupKFold(5); out=np.zeros(len(y))
for tr,te in gkf.split(X,y,groups):
    m=GBR(**P); m.fit(X[tr],y[tr]-got[tr]); out[te]=m.predict(X[te])+got[te]
for lo,hi in [(1,10),(11,12),(13,15),(16,18)]:
    m_=(y>=lo)&(y<=hi); e=np.abs(out[m_]-y[m_]); e0=np.abs(got[m_]-y[m_])
    print("dan %2d-%2d n=%4d  ours %.3f/%4.1f%%  boost(cv) %.3f/%4.1f%%"%(lo,hi,m_.sum(),e0.mean(),100*(e0<=.2).mean(),e.mean(),100*(e<=.2).mean()))
# final fit on everything
m=GBR(**P); m.fit(X,y-got)
print("init",m.init_.constant_ if hasattr(m.init_,'constant_') else m.init_, "lr",m.learning_rate)
trees=[]
for est in m.estimators_:
    t=est[0].tree_
    trees.append({
        "f":[int(v) for v in t.feature],
        "t":[round(float(v),6) for v in t.threshold],
        "l":[int(v) for v in t.children_left],
        "r":[int(v) for v in t.children_right],
        "v":[round(float(v[0][0])*m.learning_rate,6) for v in t.value],
    })
init=float(np.ravel(m.init_.constant_)[0])
model={"name":"interlude-dan-boost-v1","target":"residual over the current dan pipeline",
       "trained_rows":len(y),"features":len(fcols),"init":round(init,6),"trees":trees}
s=json.dumps(model,separators=(',',':'))
open('prelude/src/Calculator/Dan/config/dan_boost_model.json','w').write(s)
print("model bytes",len(s),"trees",len(trees),"nodes",sum(len(t['f']) for t in trees))
print("residual std",float((y-got).std()))
# how much the shipped model moves a chart (in-sample sanity)
corr=m.predict(X); print("corr mean %.3f min %.3f max %.3f"%(corr.mean(),corr.min(),corr.max()))
