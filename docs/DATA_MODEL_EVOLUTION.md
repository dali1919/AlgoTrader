# Data model evolution

## Delivery rules

Every behavior change follows a verified red/green/refactor cycle. Global production C# line coverage and changed-source coverage must both remain at least 80%; existing CI denominators and assembly completeness checks remain unchanged. Integration tests use isolated SQLite files and mocked network services.

## Ordered increments

1. Protect point-in-time document evidence: immutable version provenance, conservative legacy availability, exact UTC boundaries, incomplete extraction exclusion, and consistent archive/research reads.
2. Introduce stable instrument identity, dated provider mappings, explicit research proxies, and historical universe membership.
3. Preserve provider price revisions and adjustment conventions; establish a canonical series and replace the independently written close-only copy with a rebuildable projection.
4. Store versioned exchange sessions, suspensions and expected availability to detect holes common to all peer series.
5. Separate feature observations from outcome labels, version feature schemas, and support multiple instruments, horizons and definitions per event.
6. Add evidence-to-event validation lineage and explicit model/dataset/code/configuration provenance.
7. Add cross-provider ingestion runs, item results, quality issues and quarantine with restartable workflows.
8. Complete macro series metadata and deterministic source/revision selection.
9. Strengthen relational constraints within each storage boundary and add explicit links across independently stored contexts.
10. Extend numbered migrations, upgrade fixtures and migration integrity checks across all stores.

Each increment requires its own failing regression tests, compatible migration strategy and measured CI results before it is considered complete.

## Document availability policy

A publication date is not proof that today's retrieved content existed at that date. Unproven Fed versions become usable at their capture time, bounded below by publication. Proven immutable archive captures and explicitly supplied provider timestamps keep their defensible availability. Collection time and public availability are different facts.

Legacy rows are retained. Their capture timestamps provide conservative availability; malformed or absent timestamps must never be guessed. Incomplete extractions do not become research evidence. Versions remain identifiable in stored inputs and input hashes so walk-forward folds can filter availability independently.

This first increment does not claim to complete the remaining instrument, market, training and ingestion migrations.
