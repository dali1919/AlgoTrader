# Documentation

Start with the [project README](../README.md) for current capabilities and [certification status](certification/README.md) for accepted Lot 1/Lot 2 evidence and exclusions.

## Setup and operation

- [API guide](API_GUIDE.md), [business API ownership](HOST_MVC_STRUCTURE.md), [benchmark endpoints](BENCHMARK_TEST_API.md).
- [Operations and recovery](OPERATIONS.md), [logging](LOGGING.md), [cost and asset limits](COST_CONTROLS_V13.md).
- [Provider configuration](DATA_PROVIDERS.md), [market ingestion semantics](MARKET_DATA_PROVIDERS.md), [provider benchmark](MARKET_DATA_PROVIDER_BENCHMARK.md).
- [Initial-load acceptance](INITIAL_LOAD_QUALIFICATION.md), [Fed document acceptance](FED_DOCUMENTS_ACCEPTANCE.md), [news archives](ARCHIVE_NEWS_LOADS.md), [archive corrections](ARCHIVE_CORRECTIONS.md).

## Architecture and data

- [Architecture and data model](PROJECT_ARCHITECTURE_AND_DATA_MODEL.md), [dependency boundaries](CLEAN_ARCHITECTURE.md), [engineering limits](INDUSTRIAL_ARCHITECTURE.md).
- [Architecture decisions](adr/): retained decisions, including selected persistence owners, revision-aware research, aggregation and market recovery.
- [Data model evolution](DATA_MODEL_EVOLUTION.md), [optional adjusted close](OPTIONAL_ADJUSTED_CLOSE.md), [research validation](RESEARCH_VALIDATION.md), [strategy engine](STRATEGY_ENGINE.md).

## Qualification

- [Current Lot 1/Lot 2 status, scope and evidence](certification/README.md).
- [Lot 1 closure](certification/LOT1_CLOSURE.md), [baseline](certification/LOT1_BASELINE.md), [requirement matrix](certification/LOT1_TRACEABILITY.md), [owned follow-ups](certification/LOT1_GAPS.json).
- [Issued Lot 2 certificate and reproduction](certification/LOT2_REFERENCE_CERTIFICATE.md), [scope contract](certification/LOT2_REFERENCE_CERTIFICATION.json), [Yahoo reference rule](certification/LOT2_YAHOO_REFERENCE_QUALIFICATION.md).
- [Separate global Lot 2 qualification](certification/LOT2_QUALIFICATION.md), [retained global assessment](certification/LOT2_INTEGRITY.md).

Lot 1 assessment exports and the global Lot 2 assessment are evidence-bound historical baselines. Their older counts are not a consolidated current release verdict. Read the status page before interpreting an earlier blocker or test count.

## Historical context

Dated audits, root audit reports, earlier Lot 2 acquisition/remediation campaigns and feature guides with version suffixes record their original scope. They are retained for provenance, not a second current roadmap. Their historical failures or unimplemented features may have later dispositions; consult current guides and the certification status page. Generated reports, original captures, manifests and hashes remain unchanged.

The older feature guides cover [scenario inputs](DATA_PREDICTION_V6.md), [AI models](AI_PREDICTION_V7.md), [historical training](HISTORICAL_TRAINING_V8.md), [discovery](UNSUPERVISED_DISCOVERY_V9.md), [chronological learning](DISCOVERY_LEARNING_V10.md), [free archives](FREE_HISTORICAL_ARCHIVES_V11.md) and [discovery orchestration](DISCOVERY_V12.md). Their filenames are retained to preserve existing links.
