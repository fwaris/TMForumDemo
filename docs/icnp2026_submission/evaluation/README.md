# Purchasing evaluation artifact

This directory contains the frozen, machine-generated evidence for the cloud-purchasing showcase in the paper. Do not edit <code>purchasing_manifest.json</code> manually; regenerate it with:

~~~sh
./scripts/run-purchasing-evaluation.sh
~~~

The runner does not call an LLM. Its API transcript uses the deterministic guided conversation, unsets <code>OPENAI_API_KEY</code>, and obtains allocation, pricing, policy, and evidence decisions from the implementation.

## Pinned toolchain

The runner requires:

- .NET SDK, with the actual SDK version recorded in the manifest;
- F* 2025.12.15 and its bundled Z3 4.13.3;
- OPA 1.17.0;
- Bash, jq, curl, Git, Perl, and tar.

It first searches explicit <code>PURCHASING_FSTAR_EXE</code>, <code>TMF921_FSTAR_EXE</code>, <code>FSTAR_EXE</code>, <code>PURCHASING_OPA_EXE</code>, and <code>OPA_EXE</code> overrides, then the repository-local <code>.tools</code> cache. By default, a missing F* or OPA binary is downloaded from its pinned official release into the ignored <code>.tools</code> directory and verified with a platform-specific SHA-256 digest. Set <code>PURCHASING_EVAL_BOOTSTRAP_TOOLS=0</code> to prohibit downloads.

The built-in F* bootstrap supports Darwin arm64 and Linux x86_64. On another platform, install the exact pinned release and pass <code>PURCHASING_FSTAR_EXE</code>. OPA installation uses <code>scripts/ensure-opa.sh</code>.

The first execution may also need network access for tool or NuGet restoration. Once the pinned tools and NuGet packages are cached, the guided evaluation itself is offline.

## Executed checks

One invocation performs and records:

1. tool versions and executable hashes;
2. purchasing-filtered and complete .NET test suites;
3. the complete OPA/Rego policy test bundle, run sequentially with an explicit 30-second per-test timeout;
4. the F* purchasing core and positive worked-example module;
5. every purchasing compile-negative fixture, each required to fail for a semantic type-checking reason;
6. the TMF921 wrong-intent admission-token fixture, documenting the second-domain transfer;
7. an offline API process and exact create, q1, q2, regulated, confirm, and delete transcript.

The transcript asserts:

- q1 allocation 16/34/30 and TCO 78,417,600 cents;
- q2 allocation 20/50/30 and TCO 98,184,000 cents;
- quantity-change invalidation of allocation, quote-bound budget, and approval evidence while security is reused;
- regulated-workload reuse of allocation, quote, budget, and approval, alongside refreshed security and active residency;
- successful issuance with four authoritative attestation identifiers and a consumed budget reservation.

## Manifest contents

<code>purchasing_manifest.json</code> is written atomically from actual command and HTTP results. It includes:

- repository commit, dirty status, and SHA-256 hashes of evaluation-relevant sources;
- expected and observed tool versions plus executable hashes;
- every command, exit status, duration, complete output, and output hash;
- each exact HTTP request and response, assertion, status, duration, and response hash;
- extracted q1/q2/regulated/confirmation facts;
- API server output and hash;
- descriptive median and p95 summaries calculated from the raw command and API-action durations;
- one overall pass/fail result.

The timing groups are heterogeneous actions from one reproducibility run, not statistically valid per-component performance distributions. The manifest labels them accordingly. A paper result for allocator, OPA, checker, or end-to-end latency requires a separate repeated benchmark protocol; this runner does not infer such results from one-off actions.

Expected-failure F* fixtures pass the harness only when F* returns nonzero for verification. Missing modules, unavailable files, invalid options, and internal checker errors are treated as harness failures rather than successful negative tests.

The manifest deliberately records a dirty working tree when generated during development. A release artifact should be regenerated from the exact candidate commit so its commit, status, hashes, outputs, and timing data form one coherent snapshot.
