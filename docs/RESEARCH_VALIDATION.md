# Recherche reproductible et limites de validation

The explicit offline [Lot 6 market baseline](RESEARCH_BASELINE.md) now composes the retained price qualification, session labels, Lot 5 fold controls and shared logistic fitting. It has its own runner and source-bound report; it does not replace the HTTP discovery paths described below. The first market-only experiment does not establish predictive improvement.

The [Lot 5 dossier](certification/LOT5_RESEARCH_DATA.md) adds portable source-bound training snapshots and `ResearchWalkForward.Select` for explicit chronological folds with label-interval purge, label-release eligibility and pre-test embargo. The independent campaign covers forty frozen market asset/window datasets within the accepted 2016–2026 reconstruction basket. These additive controls do not automatically replace existing discovery/model paths or grant predictive/execution readiness.

`CertifiedForDeclaredResearchDataScope` was issued on source `d4e4d192de7d6fb2b79bf4a048d8a5b5040dfafd`: all 13 workflow executions passed, with 1,236 NUnit tests, 202 Python tests, 91.8% global and 100% changed-source C# coverage. The downloaded artifact's forty market dataset identities and portable archive/feature proof were independently recomputed. [Current evidence and exact boundaries](certification/README.md#current-combined-qualification-evidence) distinguish this research-data qualification from a validated predictive model.

> Accepted data scope: [Lot 1/Lot 2 status](certification/README.md). Lot 2 already supports retrospective R&D on the fixed ten-instrument current-vintage basket. It does not certify full macro/news corpora, historically observed factors or predictive backtests. Reuse the accepted market proofs; qualify the additional Phase B inputs and availability separately.

Update (14 October 2026): stored discovery now freezes immutable market revisions and defaults to StrictObservedAsOf for market inputs. Later-ingested backfills require explicit HistoricalReconstruction; IDs/hashes, known-by bounds and provider policy are retained in the input snapshot. See [ADR 0008](adr/0008-risk-market-routing-and-revision-aware-research.md). These market guarantees do not certify every legacy document/calendar path as strict observed-as-of; chronological folds and embargo remain insufficient on their own.

## Utilisation

Les mutations utilisent `X-Admin-Token` et `ALGOTRADER_ADMIN_TOKEN`. La recherche payante et les synchronisations restent désactivées par défaut. Aucun ordre réel n'est envoyé.

- `POST /api/archive/snapshots` : enregistrer une version documentaire immuable. Fournir `Id`, `SourceUrl` HTTPS, `Text`, `Publisher`, `PublishedAt`, `FirstAvailableAt`, `CollectedAt`, `AvailabilityBasis` (`live-collection`, `archive-capture`, `provider-timestamp`), éventuellement `RelatedSymbols`, `Claims`, `Kind`. Chaque citation d'une claim doit être présente dans le texte. Une nouvelle version exige un nouvel ID.
- `POST /api/discovery/train-validate` : validation à partir de séries `Market` fournies par l’appelant.
- `POST /api/discovery/run-stored` : validation reproductible depuis les `MarketBars` stockées. Fournir `Symbols`, `From`, `Cutoff`, `Settings`, `MaximumDocuments`. Le service lit les barres et documents archivés, calcule la couverture des séances, produit l’empreinte SHA256 des entrées et persiste le rapport. Une couverture incomplète ou invérifiable retourne HTTP 422 par défaut ; `AllowIncompleteCoverage=true` autorise une exécution exploratoire qui conserve les avertissements. `GET /api/discovery/reports/{id}` retourne les entrées, paramètres et rapport stockés.
- `GET /api/discovery/reports/{id}` : enveloppe `Report`, `InputHash`, `Settings`, `Coverage`, `Inputs`. **Évolution du contrat** : le rapport est désormais dans `Report`.
- `POST /api/discovery/portfolio` : fournir `Market`, `Forecasts` (points `Report.PhaseB`), `BaseCurrency`, `TradablePricesConfirmed=true`, éventuellement `Settings`. Retourne portefeuille avec risque, achat-conservation et momentum, sur les mêmes sessions et avec les mêmes frais.
- `GET /api/macro/vintages?series=CPIAUCSL&asOf=...` : dernière version connue à la date demandée, jamais la dernière révision connue aujourd'hui. Les vintages collectés commencent à la date du premier lancement de cette version.

Les enums de `LearningSettings` sont des nombres JSON : `Target` 0=Downside, 1=Upside, 2=Either ; `Features` 0=MarketOnly, 1=NewsOnly, 2=Combined. Les trois variantes sont évaluées sur les mêmes folds, quel que soit le choix retourné dans `PhaseB`.

`FrozenTrainingCutoff` permet de figer apprentissage et vocabulaire pour les dates suivantes. Sans ce paramètre, le modèle est réentraîné par fenêtres chronologiques, après maturation des labels et embargo. `StepDays` compte les timestamps observés, tandis que les horizons/embargos sont des jours calendaires. Les actifs doivent utiliser des timestamps quotidiens cohérents pour éviter une fréquence de réentraînement involontaire.

## Correctifs

- Le bootstrap crée les tables EF même si des tables auxiliaires existent déjà ; il préserve les données. Il ne remplace pas des migrations pour de futures modifications de colonnes.
- Les imports GDELT distinguent les métadonnées d'événements et les titres d'articles. Les métadonnées sont exclues de l'entraînement textuel. Les titres collectés en direct sont disponibles à la collecte, pas rétroactivement à leur date fournisseur. Aucun texte intégral n'est inventé à partir d'un titre.
- Lecture des archives par fenêtre et échantillonnage réparti par mois, plutôt que les derniers documents seulement. Les mois absents et la troncature sont explicites.
- Les dates UTC sont comparées sans conversion flottante SQLite, préservant la précision des ticks.
- Cache des extractions par contenu, modèle et empreinte du prompt ; budget et quota mensuel partagés entre agent et worker. Un échec de coût inconnu garde sa réservation ; le quota compte les tentatives facturables. Plusieurs processus peuvent encore effectuer simultanément la même extraction, mais les réservations de quota sont atomiques.
- Extraction structurée avec citations exactes, direction, rumeur/démenti ; aucun de ces champs ne prouve la vérité. Un petit échantillon exploratoire configurable peut franchir le filtre lexical. Les décisions de filtrage sont journalisées.
- Variables marché propres à chaque actif ; documents avec `RelatedSymbols` limités aux actifs indiqués ; documents non tagués considérés globaux. Le code ne devine pas un mapping indice/ETF ni une exposition sectorielle.
- Vocabulaire appris seulement sur l'entraînement ; nouveaux documents reçus pendant le test ; comptes par cluster pour réduire les doublons. Les centroïdes respectent les dimensions configurées et l'ordre chronologique.
- Cible baissière par défaut, séparation des hausses ; rendements attendus incluant chocs et absence de choc. Absence de folds = métriques nulles, jamais un succès ou un score artificiel.
- Portefeuille à trésorerie commune, frais/slippage, hystérésis de sortie/réentrée, exécution à une clôture strictement postérieure au signal. Données réelles négociables dans une seule devise requises ; aucune substitution implicite d'un indice par un ETF.

## Validation et limites restantes

La CI compile toute la solution avec avertissements traités en erreurs, exécute les dix suites existantes enrichies et démarre/redémarre réellement le host avec une base auxiliaire préexistante. Les fixtures sont synthétiques ou locales ; aucun coût OpenAI n'est engagé.

Une CI verte ne valide pas un avantage de trading. Avant toute sélection de modèle :

1. Constituer un corpus historique réel avec preuve de disponibilité et couverture suffisante ; les titres GDELT ne remplacent pas les articles archivés.
2. Importer des vintages historiques ALFRED ou une autre source point-in-time pour les périodes précédant la collecte. Les anciennes valeurs FRED écrasées ne sont pas récupérables par ce correctif. Les vintages ne sont pas encore des variables du classifieur de découverte.
3. Reuse the accepted Lot 2 adjustment/calendar evidence only within its exact fixed-basket reconstruction scope. Historical universe membership, delistings, factor availability, FX and any broader predictive scope still need their own qualification. Le backtest utilise des unités fractionnaires et les sessions communes ; il ne simule ni fiscalité, ni liquidité, ni impact dynamique, et ne liquide pas artificiellement la dernière position. `MaximumWeight` borne les nouvelles allocations, pas leur dérive ultérieure.
4. Fixer les paramètres avant un holdout, puis effectuer un suivi prospectif. Le gel technique de la date d'entraînement n'empêche pas un opérateur de tester plusieurs configurations sur le même holdout. Un registre prospectif signé, l'export du modèle entraîné et la promotion automatique vers production ne font pas partie de cette version.
5. Estimer l'incertitude par blocs temporels/événements et tenir compte des essais multiples. Les horizons chevauchants et actifs corrélés ne constituent pas des observations indépendantes. Aucun seuil automatique de rentabilité ou intervalle de confiance fallacieux n'est fourni.

Un LLM récent peut connaître l'histoire financière. Les analyses IA effectuées aujourd'hui sont archivées à leur disponibilité actuelle, sans être antidatées. La phase A est exploratoire et ne sert pas de preuve causale. L'IA doit encore battre les baselines sur des données indépendantes, après coûts.

## Synchronisation locale

```bash
git fetch origin
git switch master
git pull --ff-only
```

Conserver les travaux locaux sur une autre branche personnelle pour éviter les modifications concurrentes sur la branche de la PR. Les commits partagés sur GitHub servent de points de synchronisation. La fusion dans `master` reste une décision de revue.

## Funded cohort cash ledger

The offline [portfolio cash ledger](PORTFOLIO_CASH_LEDGER.md) adds source-bound daily positions, dividend receivables, documented payment dates, quantity/security events and self-financed transaction costs for individually qualified cohorts. It is separate from the host's gross reinvestment index. A reconciled historical cohort does not certify a continuous strategy, strict observed-as-of availability, or prospective trading performance.
