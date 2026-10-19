"""Fail-closed policy for the declared Quant Research data scope."""

from math import isfinite

MANDATORY_METHODS = ['AlgoTrader.UnitTests.ResearchDatasetArchiveTests.Export_CompleteCrossSourcePackage_RoundTripsDeterministically',
 'AlgoTrader.UnitTests.ResearchDatasetArchiveTests.Export_InvalidPackage_Rejects',
 'AlgoTrader.UnitTests.ResearchDatasetArchiveTests.Import_ChangedArchiveBytes_RejectsChecksumMismatch',
 'AlgoTrader.UnitTests.ResearchWalkForwardTests.Select_OverlappingAndLateLabels_PurgesWithExplicitPreTestEmbargo',
 'AlgoTrader.UnitTests.ResearchWalkForwardTests.Select_LabelKnownAtTestBoundaryOrMissing_ExcludesFromTraining',
 'AlgoTrader.UnitTests.ResearchWalkForwardTests.Select_ReorderedRowsAndRepeatedEventName_PreservesDatedIdentity',
 'AlgoTrader.UnitTests.ResearchWalkForwardTests.Select_InvalidWindow_Rejects',
 'AlgoTrader.UnitTests.ResearchWalkForwardTests.Select_FutureFeature_RejectsInsteadOfSilentlyUsingIt',
 'AlgoTrader.IntegrationTests.PortableResearchDatasetTests.Export_FreshIsolatedDatabase_ReproducesCatalogDatasetAndSourceManifest',
 'AlgoTrader.Tests.DataCertification.Tests.Lot5ResearchCampaignTests.Replay_FrozenTenAssetCorpus_EmitsFullProductionSeriesForIndependentResearchOracle',
 'AlgoTrader.Tests.DataCertification.Tests.SchemaCertificationTests.InitializeAsync_IsolatedSpecialistDatabases_ProduceStableSchemasAndMigrationLedgers',
 'AlgoTrader.IntegrationTests.DataModelMigrationTests.ApplyAsync_ReplayAndChecksumMismatchPreserveExistingData',
 'AlgoTrader.IntegrationTests.VerifiedInputSnapshotTests.FreezeAsync_ExactNativeNewsVersion_SealsReplayAndRejectsChangedUnknownOrMisdatedInputs',
 'AlgoTrader.IntegrationTests.ExactNativeSourceResolutionTests.GetMacroAsync_CorrectedSeries_ResolvesFrozenVersionAndRejectsMissingOrCorruptSource',
 'AlgoTrader.IntegrationTests.ExactNativeSourceResolutionTests.GetMarketAsync_RevisedPrice_ResolvesOriginalVersionAndChecksPayload',
 'AlgoTrader.IntegrationTests.InstrumentCatalogConfigurationTests.Create_ReorderedAssetsKeepVersionIdWhileProviderChangeCreatesNewSnapshot',
 'AlgoTrader.IntegrationTests.ResearchCatalogManifestTests.RunAsync_CatalogChangeChangesInputHashAndKeepsEarlierPersistedManifest',
 'AlgoTrader.IntegrationTests.TrainingDatasetPersistenceTests.SaveAsync_ReplayRestartAndMultipleHorizons_PreservesSeparateFeaturesAndLabels',
 'AlgoTrader.IntegrationTests.TrainingDatasetPersistenceTests.GetAsync_TamperingAndRelationalMutation_RejectsUnreliableEvidence',
 'AlgoTrader.UnitTests.TrainingDatasetIntegrityTests.Canonicalize_InvalidIntegrity_RejectsSnapshot',
 'AlgoTrader.UnitTests.ResearchWalkForwardTests.Select_EmptyTrainingOrTest_RejectsUnusableFold']
WINDOWS = [{'From': '2020-02-01', 'Id': 'COVID-2020', 'To': '2020-05-31'},
 {'From': '2022-02-01', 'Id': 'Geopolitical-2022', 'To': '2022-04-30'},
 {'From': '2022-01-01', 'Id': 'Rates-2022-2023', 'To': '2023-12-31'},
 {'From': '2026-01-01', 'Id': 'Research-2026', 'To': '2026-10-16'}]


def require(condition, message):
    if not condition:
        raise ValueError(message)


def assess(contract, evidence):
    require(contract['FullGlobalReleaseEligible'] is False and contract['GlobalLot5Certified'] is False
            and contract['ExecutionReady'] is False, 'Scoped research data cannot grant global or execution readiness')
    lot2 = evidence['Lot2']
    require(contract['InheritedCertificateId'] == lot2['CertificateId'] and contract['Scope'] == lot2['Scope']
            and lot2['ScopedReleaseEligible'] is True and lot2['Verdict'] == 'CertifiedForDeclaredReferenceScope',
            'The accepted Lot 2 certificate and exact declared scope are mandatory')
    requirements = contract['Requirements']
    require(len(requirements) == 18 and {row['Id'] for row in requirements}
            == {f'DBR-{number:03d}' for number in [*range(101, 109), *range(115, 125)]},
            'All original 18 requirements must remain individually accounted for')
    for row in requirements:
        require(row['Reason'].strip() and row['Disposition']
                == ('OutsideDeclaredPeriod' if row['Id'] == 'DBR-117' else 'MandatoryScopedControl'),
                'No mandatory control may be silently excluded')
    require(len(contract['RequiredMethods']) == len(MANDATORY_METHODS)
            and set(contract['RequiredMethods']) == set(MANDATORY_METHODS), 'Mandatory method inventory cannot be weakened')
    require(set(MANDATORY_METHODS).issubset(evidence['Methods']), 'Missing mandatory research execution')
    require(evidence['SourceBefore'] and evidence['SourceBefore'] == evidence['SourceAfter'],
            'Source must be captured before execution and unchanged at issuance')
    portable = evidence['Portable']
    require(portable['Accepted'] is True and portable['SourceFamilies'] == ['document', 'macro', 'market']
            and portable['FeatureRows'] > 0 and len(portable['ArchiveSha256']) == 64
            and len(portable['FeaturePayloadSha256']) == 64, 'Independent cross-source archive replay required')
    require(evidence['Temporal']['Decision'] == 'CertifiedForDeclaredTemporalSafetyScope'
            and evidence['Temporal']['GlobalLot3Certified'] is False, 'Fresh temporal safety qualification required')
    operational = evidence['Operational']
    require(operational['Verdict'] == 'CertifiedForDeclaredReferenceScope'
            and operational['ScopedReleaseEligible'] is True and operational['GlobalLot4Certified'] is False,
            'Fresh operational qualification required')
    require(all(isfinite(evidence[field]) and 80 <= evidence[field] <= 100
                for field in ('GlobalCoveragePercent', 'ChangedCoveragePercent')),
            'Both 80 percent production coverage gates remain blocking')
    require(contract['Windows'] == WINDOWS, 'Frozen research windows cannot be weakened')
    oracle = evidence['Oracle']
    require(oracle['Accepted'] is True and oracle['ComparedSeriesPoints'] == 54260,
            'The full retained ten-asset production series must match the independent oracle')
    expected = {(symbol, window['Id']) for symbol in contract['Scope']['Symbols'] for window in WINDOWS}
    actual = [(row['Symbol'], row['Window']) for row in oracle['Windows']]
    require(len(actual) == len(expected) and set(actual) == expected
            and all(row['Rows'] > 0 and len(row['DatasetSha256']) == 64 for row in oracle['Windows']),
            'Every fixed-basket/window dataset needs a nonempty reproducible identity')
    return {'Decision': 'CertifiedForDeclaredResearchDataScope', 'ScopedDataBacktestReady': True,
            'GlobalLot5Certified': False, 'FullGlobalReleaseEligible': False, 'ExecutionReady': False,
            'RequirementsAccountedFor': 18, 'MandatoryMethodsObserved': len(MANDATORY_METHODS),
            'ExcludedRequirementIds': ['DBR-117'], 'ExplicitExclusions': contract['ExplicitExclusions']}
