"""Restricted reference-deployment verdict; never overrides global Lot 2 criteria."""
from math import isfinite


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def number(value):
    result = float(value)
    require(isfinite(result) and result >= 0, 'Invalid measured duration')
    return result


def assess_receipts(contract, native, recovery, financial, *, actual_windows):
    require(contract['CertificateClass'] == 'ScopedReferenceDeployment' and contract['GlobalLot2Certified'] is False,
            'The scoped contract cannot authorize full global certification')
    budgets = contract['Recovery']
    require(native['ConfiguredJournalMode'] == 'WAL', 'Only the declared WAL deployment is qualified')
    require(native['NativeRowsVerified'] == 54260 and native['PrimaryRowsQualified'] == 27130,
            'Exact actual native and primary inventories are required')
    for flag in ('OriginalSourceContentHashesPreserved', 'FutureKnowledgeRejected', 'ProductionCorruptCopyRejected'):
        require(native[flag] is True, 'Missing native/source/temporal verification: ' + flag)
    before, after = native['NativeBeforeSha256'], native['NativeAfterSha256']
    require(isinstance(before, str) and len(before) == 64 and all(c in '0123456789abcdef' for c in before) and before == after,
            'Native immutable input fingerprints changed or are invalid')
    require(recovery['AllReferenceDeploymentDatabasesIncluded'] is True
            and {'Risk', 'Macro', 'Equity', 'News', 'Research', 'Aggregation', 'Legacy'} <= set(recovery['Inventory'])
            and len(recovery['Inventory']) == len(set(recovery['Inventory'])), 'Incomplete or ambiguous reference deployment inventory')
    for field in ('InitialServices', 'RestoredServices'):
        rows = recovery[field]
        require(len(rows) == len(budgets['RequiredServices']) and {row['Service'] for row in rows} == set(budgets['RequiredServices'])
                and all(row['Healthy'] is True and row['AuthenticatedReadSucceeded'] is True for row in rows),
                'Every real reference application must start and complete authenticated reads')
    require(all(row['StopMode'] == 'ForcedProcessTermination' for row in recovery['InitialServices']), 'The initial services must actually be forcibly stopped')
    for flag in ('ControlledCorruptCopyRejected', 'DamagedOriginalUnchanged', 'HealthySourceUnchanged', 'ControlledFaultOnly'):
        require(recovery[flag] is True, 'Missing controlled-fault preservation evidence: ' + flag)
    crash = recovery.get('CommittedCrashWrites')
    require(isinstance(crash, dict) and crash.get('Committed', 0) > 0
            and crash['Committed'] == crash.get('Recovered'), 'Committed crash writes missing or lost')
    measured = number(recovery['RestoreAndStartupSeconds']) + number(native['NativeVerificationSeconds'])
    require(abs(measured - number(native['EndToEndRecoverySeconds'])) <= 0.001
            and measured <= number(budgets['MaximumRecoveryIncludingStartupSeconds']), 'Measured end-to-end recovery budget exceeded or inconsistent')
    require(number(recovery['RestoreToolReport']['DataLossSeconds']) <= number(budgets['MaximumDataLossSeconds']), 'Measured backup age exceeds approved RPO')
    require(financial['Accepted'] is True and financial['PriceRows'] == 27130 and financial['IntervalsCompared'] == 54240,
            'Incomplete split/gross independent financial comparison')
    rows = financial['Series']
    require(len(rows) == 20 and len({(row['InstrumentId'], row['Series']) for row in rows}) == 20
            and len({row['InstrumentId'] for row in rows}) == 10
            and {row['Series'] for row in rows} == {'SplitOnlyIndex', 'GrossReinvestmentIndex'}
            and all(row['Accepted'] is True and row['Intervals'] == 2712 for row in rows), 'Missing or duplicated independent return series')
    require(financial['CalendarDatesCompared'] == 3942 and financial['CalendarDifferences'] == [], 'Incomplete or inconsistent core calendar comparison')
    return {'ScopedReleaseEligible': actual_windows is True and native['IsWindows'] is True,
            'GlobalLot2Certified': False, 'FullGlobalReleaseEligible': False,
            'Verdict': 'CertifiedForDeclaredReferenceScope' if actual_windows is True and native['IsWindows'] is True else 'SupportingLinuxEvidenceOnly',
            'ActualNativeRowsVerified': 54260, 'PrimaryRowsQualified': 27130,
            'FinancialIntervalsCompared': 54240, 'EndToEndRecoverySeconds': measured}
