# Machine Handoff: CSCI-RTSC Smart-Mobility Retarget

## Purpose

This repository now contains a new smart-mobility version of the proof-checked
agent-agreement work. The retarget was motivated by an August 2026 conversation
between Faisal Waris and Robert G. Reynolds about the CSCI 2026 co-located
research tracks. The chosen venue is **CSCI-RTSC: Research Track on Smart Cities
and Smart Mobility**, part of CSCI 2026 (December 16–18, 2026, Las Vegas). The
CFP listed a September 15, 2026 submission deadline and Springer Nature
proceedings.

The central framing from that conversation is:

> A service-provider agent exposes a formal, dependently typed contract that a
> consumer agent can understand and use to complete a transaction. Formal
> verification establishes that both agents agree to the exact contract without
> semantic ambiguity.

The repository turns that framing into an executable public-transit
connectivity transaction and a separate CSCI-RTSC paper. It does **not** replace
the earlier cloud-purchasing or IFS papers.

## Repository State at Handoff

- Repository root on the source machine: `E:\s\repos\TMForumDemo-1`
- Branch: `main`
- Base commit: `2cdc62f3bbacf3bf15cfea30856d4dfa753f117f`
- Tested .NET SDK: `10.0.302`
- Date of final verification: August 22, 2026
- The mobility changes are currently **uncommitted**. Transfer the complete
  working tree or commit/stash the changes before moving machines.
- `scripts/stream-hf-models-to-azure.sh` is an unrelated pre-existing untracked
  user file. It was not modified and is not part of this work.

## Implemented Scenario

Two autonomous agents negotiate temporary connectivity for a synthetic Metro
City transit operation between the Stadium District and Central Transit Hub:

- **Consumer:** municipal fleet agent.
- **Provider:** `CivicLink Connectivity Agent`.
- **Revision 1:** 40 vehicles and 60 roadside devices, no transit-priority
  coordination, total price **$6,320**.
- **Revision 2:** the fleet increases to 60 vehicles, total price **$8,720**.
  Capacity, quote, and budget evidence are refreshed; unchanged safety evidence
  is reused from revision 1.
- **Revision 3:** transit-priority coordination is enabled. The price remains
  **$8,720**. Capacity, quote, and budget evidence are reused from revision 2;
  safety and a municipal mandate are fresh.
- After proof checking and both signatures, an atomic commit creates one service
  reservation and leaves 20 units of provider capacity.

The implementation rejects infeasible capacity, unsafe emergency handling,
missing municipal authority, stale or cross-revision evidence, expired offers,
tampered signatures, cross-transaction acceptance, replay, and concurrent
duplicate commits.

One important amendment rule is intentional: if the commercial subject and
price are unchanged, a still-current quote may be reused even when wall-clock
time advances. This is covered by a dedicated regression test.

## Architecture and File Map

### Domain, proof, and protocol

- `Tmf921.IntentManagement.Api/MobilityDomain.fs`
  - Scenario types, pricing, evidence projections, canonical digests, and
    ES256/P-256 signing.
  - Cryptographic signature validation is deliberately separate from the F*
    semantic proof.
- `Tmf921.IntentManagement.Api/FStar/Mobility/VerifiedMobilityAgreement.fst`
  - Dependently typed model for admissible contracts, checked quotes, provider
    commitments, checked offers, consumer acceptance, mutual agreement, and
    consumable service reservations.
- `Tmf921.IntentManagement.Api/MobilityProofChecker.fs`
  - Generates a closed F* module for the exact offer revision and invokes the
    real F* checker.
- `Tmf921.IntentManagement.Api/MobilityProtocol.fs`
  - In-memory A2A task/state store, revision handling, evidence reuse,
    per-session serialization, atomic commit lock, replay ledger, and injected
    clock.
- `Tmf921.IntentManagement.Api/MobilityA2A.fs`
  - A2A Agent Card, message mapping, HTTP+JSON handler, and JSON-RPC support.
- `Tmf921.IntentManagement.Api/Controllers/MobilityController.fs`
  - Demonstration-facing mobility endpoints.

### A2A surface

The project uses the official preview packages:

- `A2A` version `1.0.0-preview2`
- `A2A.AspNetCore` version `1.0.0-preview2`

The Agent Card advertises:

- Agent name: `CivicLink Connectivity Agent`
- Skill: `proof-checked-transit-connectivity`
- Required extension:
  `urn:tmforum-demo:a2a:proof-checked-mobility-agreement:v1`

Runtime routes:

- `/.well-known/agent-card.json` — global Agent Card
- `/a2a/mobility` — A2A JSON-RPC endpoint
- `/a2a/mobility-http` — A2A HTTP+JSON endpoint
- `/a2a/mobility-http/card` — HTTP+JSON Agent Card
- `/a2a/mobility-http/tasks` — task listing
- `/mobility/` — interactive demonstration

### UI

- `Tmf921.IntentManagement.Api/wwwroot/mobility/index.html`
- `Tmf921.IntentManagement.Api/wwwroot/mobility/styles.css`
- `Tmf921.IntentManagement.Api/wwwroot/mobility/app.js`

The deterministic UI shows two agent swimlanes, all three revisions, evidence
freshness/reuse, proof and signature hashes, task states, and the final
reservation. The repository landing page was updated to link to it.

### Evaluation and tests

- `Tmf921.IntentManagement.Api/MobilitySchemas/MobilityProposal.schema.json`
  — JSON Schema Draft 2020-12 representation checks.
- `Tmf921.IntentManagement.Api/MobilityPolicies/mobility.rego`
  — OPA/Rego policy lane.
- `Tmf921.IntentManagement.Api/MobilityEvaluation.fs`
  — reproducible correctness matrix and timed three-revision runner.
- `Tmf921.IntentManagement.Api.Tests/MobilityAgreementTests.fs`
  — mobility-specific positive, negative, amendment, real-F*, expiry, ordering,
  and concurrency tests.
- `scripts/run-mobility-agreement-evaluation.ps1`
  — runs the complete test suite and regenerates the evaluation manifest.
- `docs/csci2026_rtsc/evaluation/mobility_agreement_manifest.json`
  — frozen machine-readable evaluation output used by the paper.

The paper compares four implemented checking boundaries: JSON Schema,
procedural F#, OPA/Rego, and the F* agreement boundary. The timed evaluation
runs the real three-revision path, launches F*, signs both sides, and commits.

## Paper Artifacts

- `docs/csci2026_rtsc/csci2026_rtsc.tex` — paper source
- `docs/csci2026_rtsc/csci2026_rtsc.bib` — bibliography
- `docs/csci2026_rtsc/csci2026_rtsc.pdf` — final rendered paper
- `docs/csci2026_rtsc/README.md` — short build notes

Title:

**Proof-Checked Agent Agreements for Smart Mobility: Dependently Typed
Transit-Connectivity Transactions over A2A**

Authors: Faisal Waris and Robert G. Reynolds.

The PDF is 14 letter-size pages and uses the repository's Springer LNCS/CCIS
class and bibliography style from `docs/ifs_2027`. All scenario organizations,
prices, inventory, mandates, and events are synthetic. The paper avoids claiming
production or city-scale latency and explicitly distinguishes semantic proof
from cryptographic identity and durable transaction guarantees.

## Final Verification Results

- Full .NET suite: **59 passed, 0 failed, 0 skipped**.
- Mobility-specific tests: **11**.
- Evaluation: **30/30** measured transactions accepted.
- Median in-process latency: **501.35645 ms** (reported as 501.4 ms).
- P95 latency: **518.247 ms** (reported as 518.2 ms).
- Range: **492.4178–525.2488 ms**.
- Real F* type checking was exercised by tests and every measured evaluation
  transaction.
- The complete UI sequence—revision 1, vehicle-count amendment, priority
  amendment, proof, acceptance, and commit—was exercised in a browser.
- Agent Card plus A2A send, get, list, and cancel operations were live-tested.
- All 14 PDF pages were rendered and visually inspected; the final PDF has no
  known clipping, overlap, or unresolved placeholder text.

## Reproducing on Another Machine

Run these commands from the repository root in PowerShell unless noted.

### 1. Restore dependencies and install/check F*

```powershell
dotnet restore
powershell -ExecutionPolicy Bypass -File scripts/ensure-fstar.ps1
```

F* executable resolution, in priority order, is:

1. `TMF921_FSTAR_EXE`
2. `FSTAR_EXE`
3. configured tool path
4. `.tools/fstar/bin/fstar.exe`
5. `tools/fstar/bin/fstar.exe`
6. `fstar.exe` on `PATH`

Z3 can similarly be supplied through `TMF921_Z3_EXE` or `Z3_EXE`.

### 2. Run tests

```powershell
dotnet test Tmf921.IntentManagement.Api.Tests/Tmf921.IntentManagement.Api.Tests.fsproj --no-restore
```

Expected result: 59/59 passing. Timing will vary by host because tests invoke
the external F* process.

### 3. Regenerate evaluation evidence

```powershell
powershell -ExecutionPolicy Bypass -File scripts/run-mobility-agreement-evaluation.ps1
```

This rewrites:

`docs/csci2026_rtsc/evaluation/mobility_agreement_manifest.json`

Because latency is host-dependent, update the rounded values in the abstract,
Section 7.3, Table 5, and conclusion if the manifest is regenerated for a paper
release. Search the TeX source for `501.4`, `518.2`, `492.4`, `525.2`, and
`526`.

### 4. Run the service and demonstration

```powershell
dotnet run --project Tmf921.IntentManagement.Api/Tmf921.IntentManagement.Api.fsproj
```

Default development URLs are:

- `http://localhost:5001/mobility/`
- `http://localhost:5001/.well-known/agent-card.json`
- `https://localhost:7167/mobility/` when the HTTPS launch profile is active

### 5. Rebuild the paper

On a machine with Bash, use the repository helper:

```bash
.codex/skills/tex-pdf-build/scripts/build_tex_pdf.sh docs/csci2026_rtsc/csci2026_rtsc.tex
```

Or run Tectonic from the paper directory:

```powershell
Set-Location docs/csci2026_rtsc
tectonic -X compile --outdir . --outfmt pdf --print --untrusted csci2026_rtsc.tex
```

The expected output is `docs/csci2026_rtsc/csci2026_rtsc.pdf`, currently 14
pages. Render and inspect the PDF again after any substantive text, table,
figure, or metric change.

## Known Caveat

Build and tests succeed, but the preview A2A SDK currently produces a NuGet/MSBuild
resolution warning: the repository directly references
`Microsoft.Extensions.AI.Abstractions` 10.2 while an A2A transitive dependency
requests 10.4. The build selects 10.2 and the tested runtime paths work. Treat
this as dependency hygiene to revisit when moving off `A2A` preview 2, not as a
current functional failure.

## Recommended Transfer Checklist

1. Preserve all uncommitted tracked and untracked mobility files listed above.
2. Exclude build outputs (`bin/`, `obj/`) and temporary PDF page renders.
3. Do not accidentally include or delete the unrelated
   `scripts/stream-hf-models-to-azure.sh` file.
4. On the destination machine, restore packages, provision F*/Z3, run all 59
   tests, regenerate the evaluation manifest if desired, and rebuild/inspect the
   14-page PDF.
5. Before submission, re-check the live CSCI-RTSC author instructions, page
   limits, template requirements, deadline, and submission portal because those
   external details may have changed since the August 2026 email.
