# Proof-Checked Business Conversations: Verified Cloud Allocation and Composable Intent Admission

## Abstract

Conversational business systems increasingly turn natural-language goals into artifacts that allocate money and infrastructure. Validation of the final record is insufficient when its authority depends on a computed plan and on evidence collected across revisions. We present an executable cloud-purchasing protocol in which F* dependent types connect a request, an inventory snapshot, a cost-minimal multi-zone GPU allocation, an allocation-derived quote, and budget, security, approval, and residency attestations. The bounded allocator returns a plan whose type proves capacity, redundancy, concentration, regional, and minimal-cost properties. Later witnesses are indexed by exactly the facts they certify, so an amendment invalidates only affected evidence and stale evidence cannot compose into an issuable order. A guided chat demonstrates an 80-GPU purchase, a 100-GPU amendment, and a regulated-workload extension. We compare the same canonical snapshots with JSON Schema, procedural F#, and OPA/Rego. These baselines may express or recompute the same predicates; the distinction is that dependent types place the computation, its certificate, and the consumer's authority in one checked interface. We then show TMF921 intent admission as a second-domain instantiation of the same composition pattern. The result is a precise trust boundary around non-deterministic conversation without treating the language model as a business authority.

## 1. Introduction

Natural language is becoming an operational interface. An employee asks for cloud capacity, an agent revises a quote, or a network operator submits a service intent. The conversation may be flexible, but the resulting authority must not be: a purchase order should identify an allocation that fits inventory, satisfies resilience policy, is priced exactly, and carries evidence tied to the same business facts.

This is more than static record validation. A request for 80 H100 GPUs must first be allocated across availability zones. Counts must sum to 80, remain within a particular inventory snapshot, put 20–50% of the request in each of three zones, and minimize cost. Pricing must be derived from that exact allocation. A later quantity amendment must invalidate the old quote and price-dependent approvals, while a workload-only amendment should preserve commercial evidence and replace security evidence.

JSON Schema can describe structure and local bounds. Procedural code and OPA/Rego can compute plans and evaluate all of the same current-state predicates. The claim is therefore not computational exclusivity. It is that dependent types make the computed result, its exact inputs, its proof, later evidence, and the consumer's authority one checked interface. A conventional solution can emulate this by adding immutable identifiers, certificates, sealed result types, and restricted consumers; those mechanisms reconstruct the relevant typed boundary.

The contributions are:

1. An executable cloud-purchasing showcase centered on verified allocation and allocation-derived TCO.
2. A compositional evidence model whose indices both prevent stale evidence and make safe reuse explicit.
3. A fair comparison with JSON Schema, procedural F#, and OPA/Rego that separates predicate expressiveness from construction and consumption guarantees.
4. TMF921 intent admission as a second-domain instantiation of the same pattern.

## 2. Running Case: A Computational Purchase

The purchase uses synthetic vendor “Nimbus Compute.” Approval policy requires Manager authority through $100,000, Director plus Finance through $900,000, and VP plus Finance above $900,000. The synthetic inventory is:

| Zone | H100 capacity | Price/GPU-month |
|---|---:|---:|
| <code>us-east-1a</code> | 40 | $920 |
| <code>us-east-1b</code> | 50 | $900 |
| <code>us-east-1c</code> | 30 | $880 |

For requested quantity <code>N</code>, allocation <code>x = (xa, xb, xc)</code> is feasible exactly when:

- <code>xa + xb + xc = N</code>;
- every count is positive and no larger than that snapshot's zone capacity;
- <code>5 × xz >= N</code> and <code>2 × xz <= N</code> for every zone, giving 20% minimum and 50% maximum concentration; and
- every selected zone is in the approved region.

The allocator minimizes <code>Σ(xz × zonePricez)</code> over all feasible plans.

For term <code>m</code>, the exact quote is:

~~~text
compute term cost C = m × Σ(xz × zonePricez)
storage term cost S = m × N × $10
discount D = floor(1,000 × C / 10,000)
             when N >= 50 and m >= 12; otherwise 0
term TCO T = C + S − D
~~~

Money is integer cents, rates are basis points, and rounding is floor-to-cent.

### 2.1 Three-act guided conversation

**Act I — initial request.** The buyer requests 80 H100 GPUs for 12 months in <code>us-east-1</code>, charged to <code>AI-42</code>, for a confidential workload. The verified optimum is <code>(16, 34, 30)</code>. Compute term cost is $860,640; storage is $9,600; discount is $86,064; and TCO is $784,176. A synthetic $800,000 reservation, security clearance, and Director plus Finance approvals construct <code>PurchaseOrderReady(q1)</code>. The bot still waits for explicit confirmation.

**Act II — quantity amendment.** The buyer changes the quantity to 100. The verified optimum becomes <code>(20, 50, 30)</code>. Compute term cost is $1,077,600; storage is $12,000; discount is $107,760; and TCO is $981,840. Security is reusable because vendor, region, and workload are unchanged. The old allocation, quote, budget, and approvals are indexed by the previous inputs and cannot compose with this revision. A $1,000,000 reservation and VP plus Finance approvals complete <code>PurchaseOrderReady(q2)</code>.

**Act III — regulated extension.** The buyer reclassifies the unchanged purchase as regulated US healthcare data. Allocation, quote, budget, and approvals remain reusable. Security must be refreshed for the new workload, and the regulated profile introduces an independent residency witness. Allocation, pricing, budget, and approval modules are unchanged. Final confirmation atomically consumes the reservation and emits the issued order.

An inventory-change scenario additionally demonstrates that a plan for <code>inv1</code> cannot be used as an allocation for <code>inv2</code>, even when requested quantity is unchanged.

## 3. Verified Allocation and Pricing

The bounded F* allocator enumerates zone A and B counts, derives zone C, retains feasible plans, and selects the minimum using a deterministic tie-break.

~~~fstar
type optimal_allocation
  (n:commercial_need)
  (inv:inventory_snapshot) =
  a:allocation n inv {
    forall (a':allocation n inv).
      monthly_compute_cost inv a <=
      monthly_compute_cost inv a'
  }

type allocation_search_result
  (n:commercial_need)
  (inv:inventory_snapshot) =
  r:option (optimal_allocation n inv) {
    match r with
    | None -> forall (_:allocation n inv). False
    | Some _ -> True
  }

val allocate :
  n:commercial_need ->
  inv:inventory_snapshot ->
  Tot (allocation_search_result n inv)
~~~

The search is intentionally small and transparent. Completeness is established over finite capacity bounds. Every <code>Some a</code> carries feasibility and minimality evidence. A separate brute-force oracle is used only for differential testing.

The named refinement <code>optimal_allocation n inv</code> is the feasible, globally minimal value returned by <code>allocate</code>. The quote depends on the precise need, inventory, and optimal allocation:

~~~fstar
type checked_quote
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a:optimal_allocation n inv) =
  q:quote_data {
    q.compute_term_cents = compute_term_cost n inv a /\
    q.storage_term_cents = storage_term_cost n /\
    q.discount_cents = discount_amount n inv a /\
    q.total_term_cents = total_term_cost n inv a
  }
~~~

A forged total cannot inhabit the quote type used by the next stage. A quote for another request, allocation, or inventory has a different type.

## 4. Composable Evidence and Issuance

Evidence depends only on relevant projections:

- <code>commercial_need</code>: SKU, region, quantity, and term;
- <code>purchase_context</code>: commercial need, cost center, and workload;
- <code>budget_reservation cost_center quote</code>;
- <code>security_clearance vendor region workload</code>;
- <code>approval cost_center quote</code>; and
- <code>residency_clearance allocated_zones workload</code>.

The standard profile needs no residency witness; the regulated profile does. The pure authority boundary is:

~~~fstar
val compose_ready :
  p:purchase_profile ->
  r:purchase_context ->
  inv:inventory_snapshot ->
  a:optimal_allocation r.commercial inv ->
  q:checked_quote r.commercial inv a ->
  e:purchase_evidence p r inv a q ->
  Tot (purchase_order_ready p r inv a q)
~~~

This yields selective invalidation:

| Revision | Allocation | Quote | Budget | Approval | Security | Residency |
|---|---|---|---|---|---|---|
| 80 GPUs, confidential | new | new | new | new | new | not required |
| 100 GPUs, confidential | replace | replace | replace | replace | reuse | not required |
| 100 GPUs, regulated | reuse | reuse | reuse | reuse | replace | newly required |
| same need, new inventory | replace | replace | replace | replace | reuse | profile-dependent |

The runtime seals a checked term as opaque <code>CheckedPurchaseOrderReady</code>. Only this type is accepted by commit. Commit rechecks dynamic expiry, atomically consumes the named mock reservation, and emits <code>IssuedPurchaseOrder</code>; concurrent or repeated consumption cannot issue twice.

The serialized order retains request, inventory, allocation, and quote digests; attestation identifiers; checker and policy versions; and hashes of the F* model, generated F* module, OPA policy, and JSON Schema. A chat statement such as “Alice approves” remains an untrusted claim. Only the approval adapter can return the required indexed witness.

## 5. Prototype and Comparison

The F#/ASP.NET Core service exposes session create, read, message, and delete operations under <code>/api/purchasing/v1/sessions</code>. An immutable session view contains request and inventory revisions, allocation, itemized TCO, the evidence graph, all lane outcomes, next obligation, generated artifacts and hashes, and an optional issued order.

The <code>/purchase/</code> interface combines transcript, inventory/allocation bars, constraint status, TCO, and evidence reuse/invalidation. The guided path is deterministic and works without an API key. Optional free-form text is parsed into <code>PurchaseEvent</code>; the LLM neither allocates resources nor creates attestations.

The same canonical snapshot enters four lanes:

1. JSON Schema Draft 2020-12 checks representable shape and local constraints.
2. Procedural F# independently allocates and returns post-hoc violations.
3. Pinned OPA/Rego v1.17.0 enumerates feasible plans, checks minimality, recomputes TCO, and evaluates evidence policy.
4. F* constructs the allocation, quote, evidence bundle, and purchase-ready value.

| Capability | JSON Schema | Procedural F# | OPA/Rego | F* dependent result |
|---|---|---|---|---|
| Shape/local bounds | native | native | native | native |
| General allocation computation | no | native | native | native |
| Feasibility/minimality decision | no | post-hoc | policy result | return-type proposition |
| Exact input/result binding | application | application | application | type index |
| Selective evidence reuse | application | application | application | dependency index |
| Certified result required by consumer | application | opaque wrapper | opaque wrapper | function signature |

Procedural and OPA lanes are expected to agree with F* whenever correctly rerun on the same snapshot. Only the F* lane authorizes demo commit; other lanes are observational baselines that reveal disagreement without expanding authority.

## 6. TMF921 as a Second Instantiation

The original repository case projects a selected TM Forum Intent Ontology fragment into F* and adds provider capacity, latency, reporting, and traffic-safety refinements. It remains operationally intact but now serves as transfer evidence:

| Cloud purchasing | TMF921 intent admission |
|---|---|
| Need + inventory snapshot | Intent + ontology projection |
| Verified allocation | Measurable intent witnesses |
| Allocation-indexed quote | Profile-indexed provider evidence |
| Business evidence bundle | Capacity/policy evidence bundle |
| Purchase-ready authority | Admission token |

Internally, the admission token is indexed by both provider profile and exact intent, and provider admission consumes an explicit evidence bundle. External TMF921 API contracts and existing scenarios remain unchanged.

## 7. Evaluation Methodology

No performance or reliability number is hand-entered. The scenario runner freezes tool versions, request/inventory hashes, module and policy hashes, outcomes, and raw timing samples into a reproducibility manifest. LLM parsing reliability is reported separately from admission soundness.

- **RQ1 — Verified computation:** Does F* return a feasible minimum-cost plan exactly when one exists in the bounded domain?
- **RQ2 — Cross-lane agreement:** Do procedural, OPA, and F* agree on feasibility, optimality, TCO, and admission?
- **RQ3 — Revision safety:** Which witnesses survive quantity, inventory, vendor, region, cost-center, and workload changes?
- **RQ4 — Extension:** Can residency be added without edits to allocation, pricing, budget, and approval modules?
- **RQ5 — Feasibility:** What are median and p95 allocator, OPA, checker, and guided-turn latencies?

RQ1 enumerates quantities and inventory snapshots and compares every result to an independent bounded oracle. It includes exact assertions for <code>(16,34,30)</code>/$784,176 and <code>(20,50,30)</code>/$981,840. RQ2 includes wrong totals, capacity overflow, concentration violations, nonminimal plans, discount defects, insufficient or expired budget, unsafe vendor or region, missing encryption, insufficient approval authority, and stale or missing residency evidence. RQ3–RQ4 use compile-positive and intentionally compile-negative F* fixtures. Runtime tests cover attestation expiry, single-use reservation consumption, and concurrent commit.

## 8. Discussion and Limitations

Dependent types do not uniquely enable optimization or policy evaluation. Their advantage here is to make the computed result and proof relevant to the type of every consumer, closing the gap between “a validator approved something” and “this operation consumes exactly what was approved.”

The proof establishes consistency and legal composition of accepted facts, not external truth. Inventory, catalog, budget, security, approval, and residency adapters; clock snapshot; checker bridge; host sealing code; and atomic reservation store are trusted. Conversation alone cannot mint authoritative evidence.

Exhaustive search is suitable for this three-zone benchmark, not production-scale placement. A scalable optimizer can preserve the interface by returning a certificate checked before construction. OPA enumeration is likewise a comparison workload rather than a general optimizer recommendation.

All cloud facts and attestations are synthetic; no real purchase occurs. Policy changes require rechecking, and commit must handle dynamic expiry and single-use state. Full TIO coverage and production attestation infrastructure remain outside scope.

## 9. Conclusion

Cloud purchasing demonstrates why business validity is more than a rules checklist. It depends on a computed allocation, pricing derived from that exact computation, and independently sourced evidence that remains bound to an evolving request. The F* model returns allocation with feasibility and minimality evidence, indexes later witnesses by their subjects, and grants issuance authority only through a purchase-ready dependent value. Schema, procedural, and OPA implementations may reproduce the same current-state outcome; dependent types make computation, evidence, and mandatory consumption one native, compositional interface. TMF921 shows that the pattern transfers to standards-based intent admission.

## References

The canonical bibliography is maintained in [icnp2026_submission.bib](icnp2026_submission/icnp2026_submission.bib). It includes primary sources for F*, Z3, JSON Schema Draft 2020-12, OPA/Rego and bundles, TMF921/TIO, proof-carrying code, and the related LLM validation systems cited by the LaTeX submission.
