# ML pipeline: data to artifact to registry to serving

```mermaid
flowchart LR
    subgraph sources["Public data (never committed)"]
        retail["Online Retail II<br/>UCI 502, CC BY 4.0"]
        criteo["Criteo uplift v2.1<br/>CC BY-NC-SA 4.0, research only"]
    end

    subgraph prepare["Preparation"]
        retailClean["online_retail ingest<br/>clean transactions and customers<br/>schema v1, checksums"]
        criteoClean["criteo ingest and split<br/>float32 parquet, 70/10/20<br/>row-index files"]
        demoExport["demo_export<br/>contacts.csv.gz, orders.csv.gz<br/>manifest with attribution"]
    end

    subgraph train["Training (fixed seeds and configs)"]
        rq1Tuning["rq1_tuning<br/>12 candidates per learner component,<br/>full training split only, frozen once"]
        rq1Cv["rq1_protocol cv<br/>5-fold cross-fitting x 3 repeats<br/>response, S, T, X, DR; ensemble from members"]
        rq1Final["rq1_protocol final<br/>refit on train + validation,<br/>first test opening under this procedure (access log)"]
        crmDemo["uplift.train_crm_demo<br/>S- and T-learner on the semi-synthetic<br/>crm_uplift product scenario"]
        clvFit["clv.fit<br/>BG/NBD and Gamma-Gamma MAP<br/>PyMC-Marketing"]
    end

    subgraph evaluate["Evaluation"]
        rq1Report["rq1_protocol render<br/>Qini, AUUC, uplift@k, IPW and DR policy value,<br/>decile calibration, Holm on the test split only"]
        crmEval["crm_uplift report and evaluation.json<br/>known-effect metrics, curves, deciles,<br/>customer-bootstrap intervals"]
        clvEval["clv.evaluate<br/>ranking and calibration,<br/>customer bootstrap B = 500"]
    end

    subgraph artifacts["Artifacts (git-ignored)"]
        upliftModel["crm_uplift-&lt;date&gt;-&lt;hash&gt;/<br/>manifest.json, boosters, evaluation.json"]
        clvModel["clv_bgnbd_gg-&lt;date&gt;-&lt;hash&gt;/<br/>manifest.json, parameters.json"]
        stub["stub artifacts<br/>provenance stub<br/>pipeline check only"]
        results["ml/results<br/>CSV, Markdown, curves<br/>(committed)"]
    end

    subgraph serving["Scoring service (FastAPI, profile ml)"]
        registry["artifact registry at startup<br/>manifest schema 2, checksums,<br/>feature order, served provenance"]
        endpoints["/health, /models,<br/>/score/uplift, /score/clv<br/>X-Parley-Ml-Key, batch at most 1000"]
    end

    subgraph product["Product (.NET)"]
        sync["ScoringModelsSync<br/>GET /models into insights.model_versions"]
        settings["ML settings<br/>activation and switch"]
        runs["Scoring run job<br/>pinned version, latest_scores"]
        priority["Priority list and campaign targeting"]
    end

    retail --> retailClean
    criteo --> criteoClean
    retailClean --> demoExport
    retailClean --> clvFit
    criteoClean --> rq1Tuning
    rq1Tuning --> rq1Cv
    rq1Cv --> rq1Final
    rq1Final --> rq1Report
    demoExport --> crmDemo
    crmDemo --> crmEval
    clvFit --> clvEval
    rq1Report --> results
    crmEval --> results
    clvEval --> results
    crmDemo --> upliftModel
    clvEval --> clvModel
    stub --> registry
    upliftModel --> registry
    clvModel --> registry
    registry --> endpoints
    endpoints --> sync
    sync --> settings
    settings --> runs
    runs --> priority
```

Reading guide: the pipeline starts from two public datasets that are never committed. Online Retail II is cleaned once into a frozen schema with checksums; its cleaned transactions feed the CLV fit, and the demo export built from the same frozen Parquet is the input of the semi-synthetic `crm_uplift` generator: a monthly panel of real features and real baseline outcomes, an out-of-fold baseline probability, and a simulated effect from a pre-registered scenario grid (the CRM's own seed no longer reads it). `uplift.benchmark` compares the learners on that grid with repeated customer-level cross-fitting and writes `ml/results/crm_uplift_benchmark.md`. Criteo is research-only: it is ingested and split 70/10/20. The RQ1 protocol (`ml/configs/rq1_protocol.yaml`, `rq1_tuning.yaml`) tunes every learner on the training split only and freezes the result before any cross-validation fit. Cross-validation over train and validation gives out-of-fold uplift for every row, three repeats, and the selection metrics; no learner is chosen on it. The final step refits every learner on train and validation, then opens the test split for its first opening under this procedure, recorded in the access log under the procedure hash. The same rows were opened by the previous protocol (its access log is counted in the report, not blocking), and the report is rendered from stored results only. The evaluation writes the committed tables and figures in `ml/results/` and the research conclusions. The Criteo RQ1 protocol writes research output only; the served uplift artifacts are the semi-synthetic `crm_uplift` models, one per learner spec (S, T, X, DR, ensemble, and isotonic S and T), and `ml/configs/serving.yaml` names the default learner (`s_learner`), chosen by the learner comparison on validation rows. The served CLV artifact is written by the CLV evaluation, which runs after the fit. Each served artifact is one directory under `artifacts/models/` with a schema-2 manifest that lists the files (boosters and `evaluation.json`) and their SHA-256 checksums. The FastAPI service loads that directory at startup, verifies every checksum, feature order and provenance, and refuses a manifest it cannot serve; only `public_dataset`, `semi_synthetic` and `stub` artifacts are served, so no Criteo artifact can reach a contact. The .NET side never reads the artifact directory: it calls `/models`, stores the versions in `insights.model_versions`, and an admin activates one in ML settings; a scoring run then pins that exact version and swaps `latest_scores` only after a successful run. The stub artifact exists for a clone without `uv` or without a trained model: it passes the pipeline and is never preferred over a trained model.

Verified against: `ml/configs/*.yaml` (`criteo_ingest`, `criteo_split`, `rq1_protocol`, `rq1_tuning`, `crm_uplift_demo`, `crm_uplift_generator`, `crm_uplift_benchmark`, `crm_uplift_learner_comparison`, `clv_fit`, `clv_eval`, `online_retail`, `serving`), `ml/parley_ml/datasets/**`, `ml/parley_ml/uplift/**` (including `rq1_*`), `ml/parley_ml/clv/**`, `ml/parley_ml/serving/artifacts.py` and `service.py`, `ml/parley_ml/serving/stub.py`, `ml/scripts/write_stub_artifacts.py`, `ml/Dockerfile.train` and `Dockerfile.serve`, `backend/src/Modules/Insights/Insights/Features/Scoring/Models/ScoringModelsSync.cs`, `Features/Scoring/Run/ScoringRunRunner.cs`, and the ML results in `ml/results/`.
