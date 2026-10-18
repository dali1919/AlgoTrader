# Lot 1 requirement assessment

Generated from the canonical JSON specification. VerifiedOffline means only the stated synthetic/offline oracle; it is not an independent financial certificate.

| Campaign | Requirements | Verified offline | Partial | Not run in retained case evidence | Qualification gap |
| --- | ---: | ---: | ---: | ---: | ---: |
| A | 8 | 5 | 1 | 0 | 2 |
| B | 10 | 6 | 2 | 0 | 2 |
| C | 8 | 6 | 0 | 0 | 2 |
| D | 8 | 6 | 0 | 0 | 2 |
| E | 10 | 8 | 1 | 0 | 1 |
| F | 12 | 9 | 1 | 1 | 1 |
| G | 8 | 7 | 0 | 0 | 1 |
| H | 10 | 6 | 0 | 2 | 2 |
| I | 8 | 8 | 0 | 0 | 0 |
| J | 8 | 0 | 1 | 6 | 1 |
| K | 10 | 0 | 1 | 1 | 8 |
| L | 8 | 7 | 0 | 0 | 1 |
| M | 6 | 2 | 0 | 1 | 3 |
| N | 10 | 0 | 1 | 1 | 8 |

## Requirement-to-test matrix

| ID | Requirement | Assessment | Tests | Follow-up |
| --- | --- | --- | --- | --- |
| DBR-001 | Stable instrument identity across provider renames | VerifiedOffline | InstrumentCatalogPersistenceTests.SaveAsync_ReplayRestartAndNewSnapshotPreserveHistoricalIdentity; CatalogImportWorkflowTests.SynchronizeAsync_DatedSymbolsPersistStableInstrumentLineageAndReplayWithoutNewObservations | None for this offline contract |
| DBR-002 | Explicit research proxy disclosure | VerifiedOffline | InstrumentCatalogConfigurationTests.ToMarketDataAsset_ExplicitInstrumentRetainsIdentityProxyAndEffectiveMappings | None for this offline contract |
| DBR-003 | Universe entry limits historical requests | VerifiedOffline | CatalogMarketHistoryRequestTests.Create_PeriodBeforeUniverseEntryIsNotSilentlyBackfilled | None for this offline contract |
| DBR-004 | Currency and venue identity validation | Partial | InstrumentCatalogConfigurationTests.Create_ConflictingStableIdentityRejectsConfigurationBeforePersistence; InstrumentCatalogTests.Validate_InvalidMetadataOrOrphanRelationRejectsCatalog | GAP-DBR-004 |
| DBR-005 | Catalog relation and overlap integrity | VerifiedOffline | InstrumentCatalogPersistenceTests.SaveAsync_RelationalConstraintsRejectOrphansOverlapsAndVersionMutation | None for this offline contract |
| DBR-006 | Delisting and ticker reuse truth | Gap | No qualifying test bound | GAP-DBR-006 |
| DBR-007 | Historical universe without survivorship bias | Gap | No qualifying test bound | GAP-DBR-007 |
| DBR-008 | Immutable checksummed catalog versions | VerifiedOffline | InstrumentCatalogPersistenceTests.SaveAsync_ConflictingVersionIdRejectsMutationAndKeepsStoredEvidence; InstrumentCatalogPersistenceTests.GetAsync_CorruptedHashRejectsUnreliableCatalog; InstrumentCatalogPersistenceTests.SaveAsync_ReplayRestartAndNewSnapshotPreserveHistoricalIdentity | None for this offline contract |
| DBR-009 | Raw close preserved through storage | VerifiedOffline | MarketPersistenceCertificationTests.UpsertAsync_OldMultiAssetSession_RestartPreservesRawAndAdjustedPrices | None for this offline contract |
| DBR-010 | Optional adjusted quote has paired convention | VerifiedOffline | MarketPersistenceCertificationTests.UpsertAsync_InvalidAdjustedPrice_RejectsBatchWithoutPartialWrite; AdjustedClosePersistenceTests.UpsertAsync_RawReplacement_ClearsPreviousAdjustedQuoteWithoutInventingValue | None for this offline contract |
| DBR-011 | Adjusted correction leaves raw prices unchanged | VerifiedOffline | MarketPersistenceCertificationTests.UpsertAsync_AdjustmentCorrection_PreservesOriginalRevisionAndRawClose | None for this offline contract |
| DBR-012 | Provider adjusted-weekly field semantics | VerifiedOffline | AdjustedCloseProviderTests.ParseResponse_AdjustedWeeklySeries_SeparatesCloseFromAdjustedCloseAndVolume | None for this offline contract |
| DBR-013 | Homogeneous bar-size and adjustment profile | VerifiedOffline | MarketPointInTimeCertificationTests.Select_IncompatibleProfiles_RejectsMixedTimeSeries | None for this offline contract |
| DBR-014 | Reject non-finite market OHLCV | VerifiedOffline | MarketPriceQualityTests.UpsertAsync_NonfiniteOhlcRejectsWholeBatchBeforeDatabaseIO | None for this offline contract |
| DBR-015 | Split-adjustment financial truth | Gap | No qualifying test bound | GAP-DBR-015 |
| DBR-016 | Dividend-adjustment financial truth | Gap | No qualifying test bound | GAP-DBR-016 |
| DBR-017 | Corporate-action adjustment vintage eligibility | Partial | MarketPointInTimeCertificationTests.Select_AdjustedPriceRevision_PreservesRawPriceAndHistoricalAdjustment | GAP-DBR-017 |
| DBR-018 | Cross-provider numeric price reconciliation | Partial | MarketPointInTimeCertificationTests.Select_ProviderConflict_UsesConfiguredPriorityBeforeRecency | GAP-DBR-018 |
| DBR-019 | Reject bars on declared closed sessions | VerifiedOffline | PartialCalendarRegressionTests.SynchronizeAsync_PartialCalendar_RejectsKnownHolidayAndPreservesUnknownDays | None for this offline contract |
| DBR-020 | Unknown partial-calendar days stay unknown | VerifiedOffline | PartialCalendarRegressionTests.Evaluate_PartialReference_FindsKnownGapWithoutInventingUnknownSessions | None for this offline contract |
| DBR-021 | Detect a common missing session | VerifiedOffline | IndependentCalendarWorkflowTests.Evaluate_IndependentScheduleFindsCommonHoleAndRejectsUnexpectedClosedDayBar | None for this offline contract |
| DBR-022 | Persist half-day session times | VerifiedOffline | IndependentCalendarWorkflowTests.SaveAsync_RestartRetainsClosedDaysAndHalfDaySessionTimes | None for this offline contract |
| DBR-023 | Real exchange timezone and DST oracle | Gap | No qualifying test bound | GAP-DBR-023 |
| DBR-024 | Partial-window union coverage | VerifiedOffline | PartialCalendarRegressionTests.SynchronizeAsync_MultipleReferenceWindows_CertifiesOnlyAContiguousUnion | None for this offline contract |
| DBR-025 | Calendar version identity is immutable | VerifiedOffline | IndependentCalendarWorkflowTests.SaveAsync_RestartRetainsClosedDaysAndHalfDaySessionTimes | None for this offline contract |
| DBR-026 | Independent calendar source qualification | Gap | No qualifying test bound | GAP-DBR-026 |
| DBR-027 | Macro release and observed capture boundaries | VerifiedOffline | MacroTemporalCertificationTests.ReadVintagesAsync_PublicationAndObservationBoundaries_ApplyDeclaredTemporalMode | None for this offline contract |
| DBR-028 | Later macro release preserves old knowledge | VerifiedOffline | MacroTemporalCertificationTests.ReadVintagesAsync_LaterRevision_DoesNotRewriteEarlierKnowledge | None for this offline contract |
| DBR-029 | Same-release macro corrections retain identity | VerifiedOffline | MacroTemporalCertificationTests.ReadVintagesAsync_SameReleaseCorrectedAfterCapture_RetainsBothObservedValues | None for this offline contract |
| DBR-030 | Invalid macro observations are not retained | VerifiedOffline | MacroTemporalCertificationTests.SaveAsync_NonFiniteObservation_RejectsWithoutRetainingVersion; MacroTemporalCertificationTests.SaveAsync_ReleaseBeforeObservation_RejectsImpossibleChronology | None for this offline contract |
| DBR-031 | FRED pagination and vintage batching completeness | VerifiedOffline | DataQaProviderRegressionTests.GetObservationsAsync_VintageLimit_DiscoversAndBatchesActualVintageDates; DataQaProviderRegressionTests.GetObservationsAsync_BrokenPagination_FailsInsteadOfCertifyingPartialHistory; DataQaProviderRegressionTests.GetObservationsAsync_MissingPaginationMetadata_RejectsUncertifiableHistory | None for this offline contract |
| DBR-032 | Missing macro values do not break pagination | VerifiedOffline | DataQaProviderRegressionTests.GetObservationsAsync_MultiplePages_AdvancesByRawRowsIncludingMissingValues | None for this offline contract |
| DBR-033 | Macro unit and selection reference qualification | Gap | No qualifying test bound | GAP-DBR-033 |
| DBR-034 | Real macro intraday availability proof | Gap | No qualifying test bound | GAP-DBR-034 |
| DBR-035 | Retain verified raw document bytes | VerifiedOffline | DocumentProvenancePersistenceTests.GetCaptureAsync_ImmutableBytesAndCorruption_RejectsTamperedPayload | None for this offline contract |
| DBR-036 | Distinct fetches share bytes without sharing capture identity | VerifiedOffline | DocumentProvenancePersistenceTests.SaveCaptureAsync_ReplayAndIndependentFetches_DeduplicatesBytesWithoutConflatingCaptures | None for this offline contract |
| DBR-037 | Frozen document publication metadata | VerifiedOffline | DocumentVersionProvenanceWorkflowTests.SynchronizeAsync_PublicationCorrection_DoesNotRewriteOldVersionMetadata | None for this offline contract |
| DBR-038 | Live document availability equals capture | VerifiedOffline | DocumentTemporalCertificationTests.ReadWindowAsync_LiveCaptureBoundary_UsesCollectionInsteadOfPublication | None for this offline contract |
| DBR-039 | Incomplete extraction is not research evidence | VerifiedOffline | ResearchDocumentTemporalIntegrityTests.ReadWindowAsync_IncompleteExtractionDoesNotBecomeResearchEvidence | None for this offline contract |
| DBR-040 | Immutable ingestion capture and output lineage | VerifiedOffline | DocumentIngestionPersistenceTests.CompleteItemAsync_QuarantineAndReplay_ProtectsImmutableJournalAndForeignKeys | None for this offline contract |
| DBR-041 | Legacy evidence cannot invent historical capture | VerifiedOffline | DocumentProvenancePersistenceTests.InitializeAsync_LegacyVersionUpgrade_PreservesIdsAndMarksObservedMetadataWithoutInventingCaptures | None for this offline contract |
| DBR-042 | Snapshot text and metadata cannot be rewritten | VerifiedOffline | DocumentTemporalCertificationTests.SaveAsync_ConflictingIdentity_RejectsTextOrMetadataRewrite | None for this offline contract |
| DBR-043 | Deterministic raw-to-extraction replay | Partial | DocumentProvenancePersistenceTests.CompleteAttemptAsync_FailedExtractionAndNotModified_RetainsDistinctOutcomes | GAP-DBR-043 |
| DBR-044 | Independent multilingual extraction quality | Gap | No qualifying test bound | GAP-DBR-044 |
| DBR-045 | Market availability cutoff is tick-exact | VerifiedOffline | MarketPointInTimeCertificationTests.Select_AvailabilityBoundary_UsesInclusiveCutoff | None for this offline contract |
| DBR-046 | Market observed-knowledge cutoff is tick-exact | VerifiedOffline | MarketPointInTimeCertificationTests.Select_KnowledgeBoundary_UsesInclusiveCaptureCutoff | None for this offline contract |
| DBR-047 | Historical backfill is absent from past strict knowledge | VerifiedOffline | MarketPointInTimeCertificationTests.Select_HistoricalBackfill_IsAbsentBeforeFirstCapture; MarketPersistenceCertificationTests.ReadNativeObservationsAsync_HistoricalBackfill_StrictModeExcludesLateCapture | None for this offline contract |
| DBR-048 | Later market correction does not rewrite old cutoff | VerifiedOffline | MarketPointInTimeCertificationTests.Select_LaterCorrection_PreservesEarlierKnowledgeSnapshot | None for this offline contract |
| DBR-049 | Macro strict mode excludes later observed backfill | VerifiedOffline | MacroTemporalCertificationTests.ReadVintagesAsync_PublicationAndObservationBoundaries_ApplyDeclaredTemporalMode | None for this offline contract |
| DBR-050 | Document corrections remain fold-local | VerifiedOffline | DocumentTemporalCertificationTests.ReadWindowAsync_LaterCorrection_PreservesOriginalTextAtEarlierCutoff | None for this offline contract |
| DBR-051 | Equivalent timezone offsets use the same instant | VerifiedOffline | DocumentTemporalCertificationTests.ReadWindowAsync_EquivalentOffsetCapture_UsesSameInstantAtBoundary; MacroTemporalCertificationTests.SaveAsync_EquivalentOffsetRelease_DoesNotCreateAnotherVintage | None for this offline contract |
| DBR-052 | Market selection is permutation-stable | VerifiedOffline | MarketPointInTimeCertificationTests.Select_InputPermutation_ProducesSameOrderedVersions | None for this offline contract |
| DBR-053 | Consistent cross-domain strict cutoff propagation | Partial | SelectedSnapshotVerificationTests.FreezeAsync_SelectedMacroDocument_VerifiesProofAndPersistsNewsSnapshotWithoutCopyingSource | GAP-DBR-053 |
| DBR-054 | Future-known labels cannot enter earlier features | NotRun | TrainingDatasetIntegrityTests.Canonicalize_InvalidIntegrity_RejectsSnapshot | GAP-DBR-054 |
| DBR-055 | Replayed old macro vintage keeps first capture | VerifiedOffline | MacroTemporalCertificationTests.SaveAsync_ReplayAtLaterCapture_PreservesFirstObservedIdentity | None for this offline contract |
| DBR-056 | Equal-time conflicting revisions fail deterministically | Gap | No qualifying test bound | GAP-DBR-056 |
| DBR-057 | Configured provider precedence is explicit | VerifiedOffline | MarketPointInTimeCertificationTests.Select_ProviderConflict_UsesConfiguredPriorityBeforeRecency | None for this offline contract |
| DBR-058 | Only temporally eligible fallback is selected | VerifiedOffline | MarketPointInTimeCertificationTests.Select_PrimaryNotYetKnown_UsesEligibleBackup | None for this offline contract |
| DBR-059 | Provider end-date conventions preserve request bounds | VerifiedOffline | DataQaProviderRegressionTests.GetDailyBarsAsync_ExclusiveProviderEnd_PreservesInclusiveRequestedDate; DataQaProviderRegressionTests.GetDailyBarsAsync_AlpacaEndOfDayAndResponseClipping_PreservesOnlyRequestedSessions | None for this offline contract |
| DBR-060 | Fallback persists the actual provider lineage | VerifiedOffline | MarketHistorySynchronizerIntegrationTests.SynchronizeAsync_UsesFallbackProviderAndPersistsBothSqliteStores | None for this offline contract |
| DBR-061 | Transient provider retry is bounded | VerifiedOffline | DataQaProviderRegressionTests.GetObservationsAsync_RepeatedTransientFailure_StopsAfterBoundedAttempts | None for this offline contract |
| DBR-062 | Caller cancellation stops provider retry | VerifiedOffline | DataQaProviderRegressionTests.GetObservationsAsync_CallerCancels_PropagatesWithoutRetry | None for this offline contract |
| DBR-063 | Provider financial conventions are independently qualified | Gap | No qualifying test bound | GAP-DBR-063 |
| DBR-064 | Long Retry-After is not bypassed | VerifiedOffline | DataQaProviderRegressionTests.GetObservationsAsync_LongCoolingOffPeriod_DoesNotRetryEarly | None for this offline contract |
| DBR-065 | Canonical price and revision journal commit atomically | VerifiedOffline | MarketPersistenceCertificationTests.UpsertAsync_DatabaseFailure_RollsBackCanonicalRowsAndRevisionJournal | None for this offline contract |
| DBR-066 | Catalog root and relations commit atomically | VerifiedOffline | InstrumentCatalogPersistenceTests.SaveAsync_DatabaseFailureRollsBackRootAndAllRelations | None for this offline contract |
| DBR-067 | Retained source checksums are verified on read | VerifiedOffline | MarketPersistenceCertificationTests.ReadRevisionsAsync_TamperedPayload_RejectsChecksumMismatch; MacroTemporalCertificationTests.ReadVintagesAsync_PayloadTampering_RejectsChecksumMismatch; DocumentTemporalCertificationTests.ReadWindowAsync_SnapshotTextTampering_RejectsUnverifiedEvidence | None for this offline contract |
| DBR-068 | Startup rejects a physically corrupt existing database | NotRun | SpecialistDatabaseIntegrityTests.InitializeAsync_InvalidHeader_RejectsWithoutChangingFiles; SpecialistDatabaseIntegrityTests.InitializeAsync_CorruptUnusedIndex_RejectsBeforeAnyDatabaseChanges | GAP-DBR-068 |
| DBR-069 | Hot-journal recovery preserves committed state | NotRun | SpecialistDatabaseIntegrityTests.InitializeAsync_HotRollbackJournal_RecoversCommittedStateBeforeIntegrityCheck | GAP-DBR-069 |
| DBR-070 | Operational backup and restore acceptance | Gap | No qualifying test bound | GAP-DBR-070 |
| DBR-071 | Specialist schema migration baseline is stable | VerifiedOffline | SchemaCertificationTests.InitializeAsync_IsolatedSpecialistDatabases_ProduceStableSchemasAndMigrationLedgers | None for this offline contract |
| DBR-072 | Catalog foreign keys and overlap guards apply | VerifiedOffline | InstrumentCatalogPersistenceTests.SaveAsync_RelationalConstraintsRejectOrphansOverlapsAndVersionMutation | None for this offline contract |
| DBR-073 | Concurrent identical writes have precise counts | VerifiedOffline | MarketRevisionPersistenceTests.UpsertWithResultAsync_ConcurrentIdenticalBatches_CountsInsertionOnlyOnce | None for this offline contract |
| DBR-074 | Physical corruption root cause has operational evidence | Gap | No qualifying test bound | GAP-DBR-074 |
| DBR-075 | Exact market replay is idempotent | VerifiedOffline | MarketPersistenceCertificationTests.UpsertAsync_ExactReplay_DoesNotDuplicateRowsOrRevisions | None for this offline contract |
| DBR-076 | Market correction and reversion retain chronology | VerifiedOffline | MarketRevisionPersistenceTests.UpsertAsync_CorrectionReplayAndReversionPreserveChronologicalObservations | None for this offline contract |
| DBR-077 | Provider disagreement remains auditable | VerifiedOffline | MarketRevisionPersistenceTests.InsertMissingAsync_PreservesProviderDisagreementWhileKeepingCanonicalPriority | None for this offline contract |
| DBR-078 | Dated provider import replay preserves lineage | VerifiedOffline | CatalogImportWorkflowTests.SynchronizeAsync_DatedSymbolsPersistStableInstrumentLineageAndReplayWithoutNewObservations | None for this offline contract |
| DBR-079 | Retained partial calendars avoid redundant fetches | VerifiedOffline | PartialCalendarRegressionTests.SynchronizeAsync_PartialCalendarReplay_DoesNotFetchVerifiedCompleteDays | None for this offline contract |
| DBR-080 | Cancelled or invalid ingestion does not create work items | VerifiedOffline | DocumentIngestionPersistenceTests.BeginItemAsync_InvalidInputsAndCancellation_DoNotPersistItems | None for this offline contract |
| DBR-081 | Contradictory same-key market batch is rejected | VerifiedOffline | MarketPersistenceCertificationTests.UpsertAsync_ConflictingBatch_IsRejectedBeforeCanonicalOrRevisionWrite | None for this offline contract |
| DBR-082 | Single-row mutation counters distinguish all outcomes | VerifiedOffline | MarketPersistenceCertificationTests.UpsertAsync_OldMultiAssetSession_RestartPreservesRawAndAdjustedPrices; MarketPersistenceCertificationTests.UpsertAsync_ExactReplay_DoesNotDuplicateRowsOrRevisions; MarketPersistenceCertificationTests.UpsertAsync_AdjustmentCorrection_PreservesOriginalRevisionAndRawClose | None for this offline contract |
| DBR-083 | HTTP invalid input contract is stable | NotRun | DataQaHttpRegressionTests.Request_InvalidInput_ReturnsClientErrorsAndRemainsUsable | GAP-DBR-083 |
| DBR-084 | HTTP date-only and explicit UTC boundaries agree | NotRun | DataQaHttpRegressionTests.ReadBarsAsync_DateOnlyAndExplicitUtc_HaveSameBoundaries | GAP-DBR-084 |
| DBR-085 | Readiness exposes selected-store failure | NotRun | DataQaHttpRegressionTests.Readiness_SelectedStoreUnavailable_Returns503AndRecoversAfterRestore | GAP-DBR-085 |
| DBR-086 | Concurrent bootstrap HTTP contract is explicit | NotRun | DataQaHttpRegressionTests.BootstrapMarketHistoryAsync_ConcurrentRequest_ReturnsConflictThenAllowsNextRun | GAP-DBR-086 |
| DBR-087 | Data purge is scoped and auditable | Gap | No qualifying test bound | GAP-DBR-087 |
| DBR-088 | HTTP mutation counters match persisted changes | NotRun | DataQaHttpRegressionTests.UpsertBarsAsync_ReplayCorrectionAndDuplicateInputs_ReportsCanonicalChangesAndPreservesRevisions | GAP-DBR-088 |
| DBR-089 | HTTP authorization cannot be bypassed | Partial | ApiRequestAuthorizationTests.IsAuthorized_AcceptsExactConfiguredToken | GAP-DBR-089 |
| DBR-090 | Controllers expose storage ports only | NotRun | OperationalControllerPortTests.Controller_StorageDependenciesAndHttpInputs_DoNotExposeProviderTypes | GAP-DBR-090 |
| DBR-091 | Repository batch-size guard rejects oversized work | Gap | No qualifying test bound | GAP-DBR-091 |
| DBR-092 | Baseline bulk-ingestion throughput budget | Gap | No qualifying test bound | GAP-DBR-092 |
| DBR-093 | Twenty-asset long-history performance budget | Partial | MarketHistorySynchronizerIntegrationTests.SynchronizeAsync_LargeUniverse_SplitsProviderBatchesWithoutLosingAssets | GAP-DBR-093 |
| DBR-094 | Provider history-window saturation is complete | NotRun | MarketAcceptanceTests.SynchronizeAsync_HistoryExceedsProviderLimit_CollectsEveryWindow | GAP-DBR-094 |
| DBR-095 | Read/write contention has a measured latency bound | Gap | No qualifying test bound | GAP-DBR-095 |
| DBR-096 | Cancellation latency is bounded under large load | Gap | No qualifying test bound | GAP-DBR-096 |
| DBR-097 | Memory remains bounded during bulk replay | Gap | No qualifying test bound | GAP-DBR-097 |
| DBR-098 | Oversized source-version reads fail explicitly | Gap | No qualifying test bound | GAP-DBR-098 |
| DBR-099 | Repeated restart stress does not drift state | Gap | No qualifying test bound | GAP-DBR-099 |
| DBR-100 | Outage and quota stress remains bounded | Gap | No qualifying test bound | GAP-DBR-100 |
| DBR-101 | Pinned executable certification baseline | VerifiedOffline | SchemaCertificationTests.InitializeAsync_IsolatedSpecialistDatabases_ProduceStableSchemasAndMigrationLedgers | None for this offline contract |
| DBR-102 | Migration checksum protects schema history | VerifiedOffline | DataModelMigrationTests.ApplyAsync_ReplayAndChecksumMismatchPreserveExistingData | None for this offline contract |
| DBR-103 | Frozen native input identity is immutable | VerifiedOffline | VerifiedInputSnapshotTests.FreezeAsync_ExactNativeNewsVersion_SealsReplayAndRejectsChangedUnknownOrMisdatedInputs | None for this offline contract |
| DBR-104 | Retained native versions resolve after correction | VerifiedOffline | ExactNativeSourceResolutionTests.GetMacroAsync_CorrectedSeries_ResolvesFrozenVersionAndRejectsMissingOrCorruptSource; ExactNativeSourceResolutionTests.GetMarketAsync_RevisedPrice_ResolvesOriginalVersionAndChecksPayload | None for this offline contract |
| DBR-105 | Canonical catalog order stabilizes research identity | VerifiedOffline | InstrumentCatalogConfigurationTests.Create_ReorderedAssetsKeepVersionIdWhileProviderChangeCreatesNewSnapshot; ResearchCatalogManifestTests.RunAsync_CatalogChangeChangesInputHashAndKeepsEarlierPersistedManifest | None for this offline contract |
| DBR-106 | Frozen dataset separates feature and label definitions | VerifiedOffline | TrainingDatasetPersistenceTests.SaveAsync_ReplayRestartAndMultipleHorizons_PreservesSeparateFeaturesAndLabels | None for this offline contract |
| DBR-107 | Frozen dataset mutation is rejected | VerifiedOffline | TrainingDatasetPersistenceTests.GetAsync_TamperingAndRelationalMutation_RejectsUnreliableEvidence | None for this offline contract |
| DBR-108 | Portable cross-source research export reproduces independently | Gap | No qualifying test bound | GAP-DBR-108 |
| DBR-109 | Configured API token comparison is exact | VerifiedOffline | ApiRequestAuthorizationTests.IsAuthorized_RejectsMissingOrMismatchedTokens; ApiRequestAuthorizationTests.IsAuthorized_AcceptsExactConfiguredToken; ApiRequestAuthorizationTests.IsAuthorized_RejectsUnicodeTokenWithDifferentUtf8Length | None for this offline contract |
| DBR-110 | Secrets are redacted from operational evidence | Gap | No qualifying test bound | GAP-DBR-110 |
| DBR-111 | Document fetching enforces network trust boundaries | Gap | No qualifying test bound | GAP-DBR-111 |
| DBR-112 | Operational quota accounting survives restart | NotRun | OperationalControllerPortTests.StartAsync_InjectedQuota_ReportsSelectedUsageAcrossHttpAndRestart | GAP-DBR-112 |
| DBR-113 | Specialist persistence scopes are distinct | VerifiedOffline | SchemaCertificationTests.InitializeAsync_IsolatedSpecialistDatabases_ProduceStableSchemasAndMigrationLedgers | None for this offline contract |
| DBR-114 | Retention and recovery runbook is executable | Gap | No qualifying test bound | GAP-DBR-114 |
| DBR-115 | Feature availability and label maturity are independent | NotRun | TrainingDatasetIntegrityTests.Canonicalize_InvalidIntegrity_RejectsSnapshot | GAP-DBR-115 |
| DBR-116 | Walk-forward evaluation uses purge and embargo | Gap | No qualifying test bound | GAP-DBR-116 |
| DBR-117 | Independent 2008 crisis data acceptance | Gap | No qualifying test bound | GAP-DBR-117 |
| DBR-118 | Independent COVID-19 data acceptance | Gap | No qualifying test bound | GAP-DBR-118 |
| DBR-119 | Independent 2022 geopolitical event acceptance | Gap | No qualifying test bound | GAP-DBR-119 |
| DBR-120 | Independent monetary-policy revision acceptance | Gap | No qualifying test bound | GAP-DBR-120 |
| DBR-121 | Raw versus adjusted return economic acceptance | Gap | No qualifying test bound | GAP-DBR-121 |
| DBR-122 | Delisted/proxy universe economic acceptance | Gap | No qualifying test bound | GAP-DBR-122 |
| DBR-123 | Executable-price research scope is explicit | Gap | No qualifying test bound | GAP-DBR-123 |
| DBR-124 | Certification release verdict fails closed | Partial | No qualifying test bound | GAP-DBR-124 |
