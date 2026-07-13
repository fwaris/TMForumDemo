# Proof-Checked Business Conversations

This repository demonstrates how dependent types can mediate natural-language
business conversations into checked operational artifacts. Its primary case is
a guided cloud-GPU purchase with a verified minimum-cost allocation, exact
allocation-derived pricing, and evidence-bound issuance. The existing TM Forum
**TMF921 Intent Management API** remains as a second, standards-based case.

**Showcase home after startup:** `http://localhost:8080/`

- Cloud purchasing: `http://localhost:8080/purchase/`
- TMF921 intent admission: `http://localhost:8080/demo/`

## Try The Demo First

The purchasing story is deterministic and works without an API key:

```bash
docker compose up --build
```

Open `http://localhost:8080/purchase/` and follow the suggested turns. The
conversation demonstrates the 80-GPU optimum, a 100-GPU amendment with
selective evidence invalidation, and a regulated-workload residency extension.

The `Offline parser` control keeps the reproducible path fully deterministic.
Toggle it to `Live parser` to let the configured model translate otherwise
unrecognized wording into one structured `PurchasingEvent`. The model can only
propose a state transition or clarification: it cannot allocate GPUs, price the
order, create attestations, or authorize commit. Explicit budget and approval
statements from chat are retained as untrusted claims.

Set `OPENAI_API_KEY` only when edited/ad-hoc natural-language input or the live
TMF921 path is needed:

Create a local `.env` file:

```bash
cp .env.example .env
```

Edit `.env` and set `OPENAI_API_KEY` to your real key, then start the app:

```bash
docker compose up --build
```

You can also run with a shell environment variable instead of `.env`:

```bash
docker build -t tmf921-intent-api .
docker run --rm -p 8080:8080 -e OPENAI_API_KEY="$OPENAI_API_KEY" tmf921-intent-api
```

Useful demo smoke checks:

```bash
curl http://localhost:8080/health
curl -X POST http://localhost:8080/api/purchasing/v1/sessions \
  -H 'Content-Type: application/json' -d '{"mode":"guided"}'
curl http://localhost:8080/tmf-api/intentManagement/v5/demo/featured-scenarios
curl http://localhost:8080/tmf-api/intentManagement/v5/demo/scenarios/broadcast_success_01
```

To inspect every demo scenario result from the API:

```bash
curl http://localhost:8080/tmf-api/intentManagement/v5/demo/scenarios/run
```

The demo validation API is:

```text
POST /tmf-api/intentManagement/v5/demo/validate
```

The browser page uses that endpoint after loading scenarios from:

```text
GET /tmf-api/intentManagement/v5/demo/featured-scenarios
```

If you run the app locally with `dotnet run`, use `http://localhost:5001/demo/`
instead.

## API Surface

Implemented for v1:

- `GET /health`
- `POST /api/purchasing/v1/sessions`
- `GET /api/purchasing/v1/sessions/{id}`
- `POST /api/purchasing/v1/sessions/{id}/messages`
- `DELETE /api/purchasing/v1/sessions/{id}`
- `GET /tmf-api/intentManagement/v5/intent`
- `POST /tmf-api/intentManagement/v5/intent`
- `GET /tmf-api/intentManagement/v5/intent/{id}`
- `GET /tmf-api/intentManagement/v5/intent/{id}/shell-processing`
- `PATCH /tmf-api/intentManagement/v5/intent/{id}`
- `DELETE /tmf-api/intentManagement/v5/intent/{id}`

What this shell does:

- computes a complete bounded allocation and minimum-cost witness across three availability zones
- derives compute, storage, discount, and total term costs from that allocation
- binds budget, security, approval, and residency attestations to their exact subjects
- compares JSON Schema, procedural F#, OPA/Rego, and F* over the same snapshot
- permits the mock commit only through an opaque checked purchase-ready value
- accepts TMF921-style `Intent_FVO` payloads
- classifies each expression as structured JSON-LD, structured normalizable input, natural language, or ambiguous input
- normalizes structured and successfully checked natural-language intents into JSON-LD
- writes file-based sidecar artifacts for canonical IR, normalized JSON-LD, generated F* modules, and checker results
- exposes shell processing metadata and raw checked F* output at `GET /tmf-api/intentManagement/v5/intent/{id}/shell-processing`
- stores intents in memory
- returns a spec-shaped shell resource with `id`, `href`, timestamps, lifecycle status, and normalized expressions where available

What this shell does not do yet:

- full TM921 conformance
- intent specification/report resources
- hub/listener notifications
- persistence
- production-grade LLM orchestration beyond demo NL-to-IR normalization
- advanced ontology coverage beyond the common-core shell subset

## Run Locally

```bash
dotnet run --project Tmf921.IntentManagement.Api/Tmf921.IntentManagement.Api.fsproj
```

Then open:

```text
http://localhost:5001/
```

In VS Code, use the checked-in Run and Debug profile named `default`. Its
pre-launch task installs the pinned F* checker into `.tools/fstar` and a matching
Z3 solver into `.tools/z3` on first run, so validation keeps working after the
repository is moved or cloned elsewhere. You can also bootstrap it manually:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/ensure-fstar.ps1
```

Install the pinned OPA policy engine used by the comparison lane:

```bash
scripts/ensure-opa.sh
```

On Windows:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/ensure-opa.ps1
```

## Reproduce The Purchasing Evaluation

Run the checked scenarios, positive and negative F* fixtures, OPA policies,
full .NET suite, and offline API transcript with:

```bash
./scripts/run-purchasing-evaluation.sh
```

The runner writes the machine-generated manifest to
`docs/icnp2026_submission/evaluation/purchasing_manifest.json`. It records tool
versions, source and output hashes, exact q1/q2/regulated results, command and
HTTP outcomes, and descriptive timing samples. Do not edit the manifest by
hand.

## Docker

Build and run the container:

```bash
docker build -t tmf921-intent-api .
docker run --rm -p 8080:8080 -e OPENAI_API_KEY="$OPENAI_API_KEY" tmf921-intent-api
```

The image uses Microsoft's ASP.NET runtime base image and installs F* `2025.12.15`
and OPA `1.17.0`.
It defaults to `linux/amd64` because that is the Linux binary published by F*.
The Docker demo uses checked-in scenario fixtures by default, so `/demo/` can
start without an API key, but live demo normalization requires one. The
Dockerfile does not bake in API keys. Pass runtime secrets with environment
variables or Compose when live LLM calls are needed:

```bash
docker run --rm -p 8080:8080 -e OPENAI_API_KEY="$OPENAI_API_KEY" tmf921-intent-api
```

Or use Compose, which reads `OPENAI_API_KEY` from `.env` or your shell:

```bash
cp .env.example .env
# edit .env and set OPENAI_API_KEY
docker compose up --build
```

If your network uses TLS inspection, pass your local CA bundle as a build secret:

```bash
docker build --secret id=ca_bundle,src="$SSL_CERT_FILE" -t tmf921-intent-api .
```

Verify the container:

```bash
curl http://localhost:8080/health
curl -X POST http://localhost:8080/api/purchasing/v1/sessions -H 'Content-Type: application/json' -d '{"mode":"guided"}'
curl http://localhost:8080/tmf-api/intentManagement/v5/demo/featured-scenarios
docker run --rm --entrypoint fstar.exe tmf921-intent-api --version
docker run --rm --entrypoint opa tmf921-intent-api version
```

## Sample create request

```bash
curl -X POST http://localhost:5001/tmf-api/intentManagement/v5/intent \
  -H "Content-Type: application/json" \
  -d '{
    "name": "probeIntentExample",
    "description": "A probe intent resource",
    "lifecycleStatus": "Active",
    "version": "1.0",
    "priority": "1",
    "context": "Broadband services",
    "@type": "Intent",
    "expression": {
      "@type": "JsonLdExpression",
      "iri": "https://mycsp.com:8080/tmf-api/rdfs/expression-example-1",
      "expressionValue": {
        "@context": {
          "icm": "http://www.models.tmforum.org/tio/v1.0.0/IntentCommonModel#"
        },
        "idan:EventLiveBroadcast000001": {
          "@type": "icm:Intent",
          "icm:intentOwner": "idan:Salesforce"
        }
      }
    }
  }'
```

## Sample shell-processing response

```bash
curl http://localhost:5001/tmf-api/intentManagement/v5/intent/<intentId>/shell-processing
```

The shell-processing record includes:

- the classified input kind
- the canonical typed IR used by the shell
- normalized JSON-LD
- checker status and diagnostics
- file paths and hashes for generated sidecar artifacts
- the raw checked F* module when natural-language processing succeeded

## Sequence Diagram

See [Intent submission sequence](docs/intent_submission_sequence.md) for the current create-path flow.
