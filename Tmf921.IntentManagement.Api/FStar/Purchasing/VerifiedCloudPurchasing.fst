module VerifiedCloudPurchasing

#set-options "--split_queries always"

(*
 * Executable, proof-checked business model for purchasing a bounded cloud
 * allocation.  Monetary values are natural numbers of cents.  The model is
 * deliberately small (three availability zones) so the allocator can search
 * the complete finite space and return a value carrying its own feasibility
 * and optimality proof.
 *)

type cloud_region =
  | USEast1
  | OtherRegion

type workload_class =
  | Confidential
  | RegulatedUSHealthcare

type purchase_profile =
  | StandardPurchase
  | RegulatedPurchase

type commercial_need = {
  asset_sku:string;
  requested_region:cloud_region;
  quantity:nat;
  term_months:nat
}

type purchase_context = {
  commercial:commercial_need;
  cost_center:string;
  workload:workload_class
}

type inventory_snapshot = {
  snapshot_id:string;
  inventory_region:cloud_region;
  zone_a_permitted:bool;
  zone_b_permitted:bool;
  zone_c_permitted:bool;
  capacity_a:nat;
  capacity_b:nat;
  capacity_c:nat;
  price_a_cents_per_month:nat;
  price_b_cents_per_month:nat;
  price_c_cents_per_month:nat
}

type raw_allocation = {
  bound_asset_sku:string;
  bound_term_months:nat;
  bound_inventory_snapshot_id:string;
  zone_a_count:nat;
  zone_b_count:nat;
  zone_c_count:nat
}

let feasible
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a:raw_allocation)
  : bool =
  a.bound_asset_sku = n.asset_sku &&
  a.bound_term_months = n.term_months &&
  a.bound_inventory_snapshot_id = inv.snapshot_id &&
  n.requested_region = USEast1 &&
  inv.inventory_region = n.requested_region &&
  inv.zone_a_permitted &&
  inv.zone_b_permitted &&
  inv.zone_c_permitted &&
  a.zone_a_count + a.zone_b_count + a.zone_c_count = n.quantity &&
  a.zone_a_count > 0 &&
  a.zone_b_count > 0 &&
  a.zone_c_count > 0 &&
  a.zone_a_count <= inv.capacity_a &&
  a.zone_b_count <= inv.capacity_b &&
  a.zone_c_count <= inv.capacity_c &&
  5 `op_Multiply` a.zone_a_count >= n.quantity &&
  5 `op_Multiply` a.zone_b_count >= n.quantity &&
  5 `op_Multiply` a.zone_c_count >= n.quantity &&
  2 `op_Multiply` a.zone_a_count <= n.quantity &&
  2 `op_Multiply` a.zone_b_count <= n.quantity &&
  2 `op_Multiply` a.zone_c_count <= n.quantity

type allocation (n:commercial_need) (inv:inventory_snapshot) =
  a:raw_allocation{ feasible n inv a }

let monthly_compute_cost
  (inv:inventory_snapshot)
  (a:raw_allocation)
  : nat =
  a.zone_a_count `op_Multiply` inv.price_a_cents_per_month +
  a.zone_b_count `op_Multiply` inv.price_b_cents_per_month +
  a.zone_c_count `op_Multiply` inv.price_c_cents_per_month

(* Produce the only allocation at coordinates (a_count,b_count), deriving c. *)
let candidate_at
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a_count:nat)
  (b_count:nat)
  : Tot (r:option (allocation n inv) {
      match r with
      | None ->
          (forall (other:allocation n inv).
             ~ (other.zone_a_count = a_count /\
                other.zone_b_count = b_count))
      | Some candidate ->
          candidate.zone_a_count = a_count /\
          candidate.zone_b_count = b_count
    }) =
  if a_count + b_count <= n.quantity then
    let candidate = {
      bound_asset_sku = n.asset_sku;
      bound_term_months = n.term_months;
      bound_inventory_snapshot_id = inv.snapshot_id;
      zone_a_count = a_count;
      zone_b_count = b_count;
      zone_c_count = n.quantity - (a_count + b_count)
    } in
    if feasible n inv candidate then Some candidate else None
  else
    None

(* Select the lower-cost member of two already-checked search results. *)
let choose_lower_cost
  (n:commercial_need)
  (inv:inventory_snapshot)
  (left:option (allocation n inv))
  (right:option (allocation n inv))
  : Tot (r:option (allocation n inv) {
      match r with
      | None -> left = None /\ right = None
      | Some selected ->
          (left = Some selected \/ right = Some selected) /\
          (forall (candidate:allocation n inv).
             (left = Some candidate \/ right = Some candidate) ==>
             monthly_compute_cost inv selected <=
             monthly_compute_cost inv candidate)
    }) =
  match left, right with
  | None, None -> None
  | Some x, None -> Some x
  | None, Some y -> Some y
  | Some x, Some y ->
      if monthly_compute_cost inv x <= monthly_compute_cost inv y
      then Some x
      else Some y

(* Best feasible allocation with a fixed A count and B in [0,b_limit]. *)
let rec search_b_prefix
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a_count:nat)
  (b_limit:nat)
  : Tot (r:option (allocation n inv) {
      match r with
      | None ->
          (forall (other:allocation n inv).
             ~ (other.zone_a_count = a_count /\
                other.zone_b_count <= b_limit))
      | Some selected ->
          selected.zone_a_count = a_count /\
          selected.zone_b_count <= b_limit /\
          (forall (other:allocation n inv).
             (other.zone_a_count = a_count /\
              other.zone_b_count <= b_limit) ==>
             monthly_compute_cost inv selected <=
             monthly_compute_cost inv other)
    })
    (decreases b_limit) =
  let current = candidate_at n inv a_count b_limit in
  if b_limit = 0 then
    current
  else
    let earlier = search_b_prefix n inv a_count (b_limit - 1) in
    choose_lower_cost n inv earlier current

(* Best feasible allocation with A in [0,a_limit], searching every B row. *)
let rec search_a_prefix
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a_limit:nat)
  : Tot (r:option (allocation n inv) {
      match r with
      | None ->
          (forall (other:allocation n inv).
             ~ (other.zone_a_count <= a_limit /\
                other.zone_b_count <= inv.capacity_b))
      | Some selected ->
          selected.zone_a_count <= a_limit /\
          selected.zone_b_count <= inv.capacity_b /\
          (forall (other:allocation n inv).
             (other.zone_a_count <= a_limit /\
              other.zone_b_count <= inv.capacity_b) ==>
             monthly_compute_cost inv selected <=
             monthly_compute_cost inv other)
    })
    (decreases a_limit) =
  let current_row = search_b_prefix n inv a_limit inv.capacity_b in
  if a_limit = 0 then
    current_row
  else
    let earlier_rows = search_a_prefix n inv (a_limit - 1) in
    choose_lower_cost n inv earlier_rows current_row

let allocation_within_inventory
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a:allocation n inv)
  : Lemma (
      a.zone_a_count <= inv.capacity_a /\
      a.zone_b_count <= inv.capacity_b /\
      a.zone_c_count <= inv.capacity_c) =
  ()

let prefix_optimal_is_global
  (n:commercial_need)
  (inv:inventory_snapshot)
  (selected:allocation n inv)
  : Lemma
      (requires
        (forall (other:allocation n inv).
           (other.zone_a_count <= inv.capacity_a /\
            other.zone_b_count <= inv.capacity_b) ==>
           monthly_compute_cost inv selected <=
           monthly_compute_cost inv other))
      (ensures
        (forall (other:allocation n inv).
           monthly_compute_cost inv selected <=
           monthly_compute_cost inv other)) =
  introduce forall (other:allocation n inv).
    monthly_compute_cost inv selected <= monthly_compute_cost inv other
  with allocation_within_inventory n inv other

let prefix_infeasible_is_global
  (n:commercial_need)
  (inv:inventory_snapshot)
  : Lemma
      (requires
        (forall (other:allocation n inv).
           ~ (other.zone_a_count <= inv.capacity_a /\
              other.zone_b_count <= inv.capacity_b)))
      (ensures (forall (_other:allocation n inv). False)) =
  introduce forall (other:allocation n inv). False
  with allocation_within_inventory n inv other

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
    | None -> forall (_candidate:allocation n inv). False
    | Some _ -> True
  }

(*
 * Public verified allocator.  A successful result is feasible for these exact
 * inputs and no other feasible allocation for the same need and snapshot is
 * cheaper.  The nested prefix searches also prove that None means infeasible.
 *)
val allocate :
  n:commercial_need ->
  inv:inventory_snapshot ->
  Tot (allocation_search_result n inv)

let allocate n inv =
  match search_a_prefix n inv inv.capacity_a with
  | None ->
      prefix_infeasible_is_global n inv;
      None
  | Some selected ->
      prefix_optimal_is_global n inv selected;
      Some selected

(* Convenience eliminator for callers that already possess any feasible plan.
 * Completeness of the finite search makes its None branch impossible. *)
let allocate_feasible
  (n:commercial_need)
  (inv:inventory_snapshot)
  (known_feasible:allocation n inv)
  : Tot (optimal_allocation n inv) =
  match allocate n inv with
  | Some selected -> selected
  | None ->
      assert (False);
      false_elim ()

(* Allocation-derived quote arithmetic. *)

let basis_points : nat = 10000
let committed_discount_bps : nat = 1000
let storage_cents_per_gpu_month : nat = 1000

let compute_term_cost
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a:raw_allocation)
  : nat =
  n.term_months `op_Multiply` monthly_compute_cost inv a

let storage_term_cost (n:commercial_need) : nat =
  (n.term_months `op_Multiply` n.quantity) `op_Multiply`
  storage_cents_per_gpu_month

let discount_eligible (n:commercial_need) : bool =
  n.quantity >= 50 && n.term_months >= 12

let discount_amount
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a:raw_allocation)
  : nat =
  if discount_eligible n
  then (compute_term_cost n inv a `op_Multiply` committed_discount_bps)
       `op_Division` basis_points
  else 0

let total_term_cost
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a:raw_allocation)
  : nat =
  compute_term_cost n inv a + storage_term_cost n - discount_amount n inv a

type quote_data = {
  quote_id:string;
  vendor:string;
  valid_until_epoch:nat;
  compute_term_cents:nat;
  storage_term_cents:nat;
  discount_basis_points:nat;
  discount_cents:nat;
  total_term_cents:nat
}

type checked_quote
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a:optimal_allocation n inv) =
  q:quote_data {
    q.compute_term_cents = compute_term_cost n inv a /\
    q.storage_term_cents = storage_term_cost n /\
    q.discount_basis_points =
      (if discount_eligible n then committed_discount_bps else 0) /\
    q.discount_cents = discount_amount n inv a /\
    q.total_term_cents = total_term_cost n inv a
  }

let make_quote
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a:optimal_allocation n inv)
  (quote_id:string)
  (vendor:string)
  (valid_until_epoch:nat)
  : checked_quote n inv a =
  { quote_id = quote_id;
    vendor = vendor;
    valid_until_epoch = valid_until_epoch;
    compute_term_cents = compute_term_cost n inv a;
    storage_term_cents = storage_term_cost n;
    discount_basis_points =
      (if discount_eligible n then committed_discount_bps else 0);
    discount_cents = discount_amount n inv a;
    total_term_cents = total_term_cost n inv a }

(* Public bilateral contract.  The seller deliberately exposes only the
 * externally meaningful envelope.  Exact capacities and per-zone prices stay
 * in inventory_snapshot and are represented publicly by a commitment. *)

type public_contract = {
  contract_id:string;
  contract_version:string;
  seller:string;
  supported_asset_sku:string;
  supported_region:cloud_region;
  minimum_quantity:nat;
  maximum_quantity:nat;
  required_zone_count:nat;
  minimum_zone_share_percent:nat;
  maximum_zone_share_percent:nat
}

let contract_covers
  (c:public_contract)
  (n:commercial_need)
  : bool =
  n.asset_sku = c.supported_asset_sku &&
  n.requested_region = c.supported_region &&
  n.quantity >= c.minimum_quantity &&
  n.quantity <= c.maximum_quantity &&
  c.required_zone_count = 3 &&
  c.minimum_zone_share_percent = 20 &&
  c.maximum_zone_share_percent = 50

type buyer_goal = {
  goal_id:string;
  required_asset_sku:string;
  required_region:cloud_region;
  preferred_quantity:nat;
  minimum_acceptable_quantity:nat;
  required_term_months:nat;
  maximum_total_cents:nat
}

type exact_string (expected:string) = value:string{ value = expected }

type provider_state_commitment
  (c:public_contract)
  (inv:inventory_snapshot) = {
  commitment_id:string;
  committed_contract_id:exact_string c.contract_id;
  committed_snapshot_id:exact_string inv.snapshot_id;
  commitment_digest:string;
  checker_module_hash:string
}

type provider_certified_offer
  (c:public_contract)
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a:optimal_allocation n inv)
  (q:checked_quote n inv a) = {
  state_commitment:provider_state_commitment c inv;
  public_contract_binding:squash (contract_covers c n);
  feasibility_and_optimality:squash (
    forall (other:allocation n inv).
      monthly_compute_cost inv a <= monthly_compute_cost inv other)
}

let buyer_accepts
  (g:buyer_goal)
  (n:commercial_need)
  (#inv:inventory_snapshot)
  (#a:optimal_allocation n inv)
  (q:checked_quote n inv a)
  : bool =
  n.asset_sku = g.required_asset_sku &&
  n.requested_region = g.required_region &&
  n.quantity >= g.minimum_acceptable_quantity &&
  n.quantity <= g.preferred_quantity &&
  n.term_months = g.required_term_months &&
  q.total_term_cents <= g.maximum_total_cents

type buyer_accepted_offer
  (g:buyer_goal)
  (c:public_contract)
  (n:commercial_need)
  (inv:inventory_snapshot)
  (a:optimal_allocation n inv)
  (q:checked_quote n inv a)
  (offer:provider_certified_offer c n inv a q) =
  squash (buyer_accepts g n q)

(* Exact-input authoritative evidence. *)

type asserted_true = b:bool{ b = true }
type approved_risk_tier = tier:nat{ tier <= 2 }

type reserved_amount
  (#n:commercial_need)
  (#inv:inventory_snapshot)
  (#a:optimal_allocation n inv)
  (q:checked_quote n inv a) =
  amount:nat{ amount >= q.total_term_cents }

type budget_reservation
  (cost_center:string)
  (#n:commercial_need)
  (#inv:inventory_snapshot)
  (#a:optimal_allocation n inv)
  (q:checked_quote n inv a) = {
  reservation_id:string;
  reservation_source:string;
  reserved_cents:reserved_amount q;
  budget_valid_until_epoch:nat;
  reservation_unconsumed:asserted_true
}

type security_clearance
  (vendor:string)
  (region:cloud_region)
  (workload:workload_class) = {
  security_attestation_id:string;
  security_source:string;
  encryption_approved:asserted_true;
  risk_tier:approved_risk_tier;
  security_valid_until_epoch:nat
}

type approval_level =
  | Manager
  | DirectorAndFinance
  | VicePresidentAndFinance

let approval_rank (level:approval_level) : nat =
  match level with
  | Manager -> 0
  | DirectorAndFinance -> 1
  | VicePresidentAndFinance -> 2

let required_approval_level (total_cents:nat) : approval_level =
  if total_cents <= 10000000 then Manager
  else if total_cents <= 90000000 then DirectorAndFinance
  else VicePresidentAndFinance

type sufficient_approval_level
  (#n:commercial_need)
  (#inv:inventory_snapshot)
  (#a:optimal_allocation n inv)
  (q:checked_quote n inv a) =
  level:approval_level {
    approval_rank level >=
    approval_rank (required_approval_level q.total_term_cents)
  }

type approval
  (cost_center:string)
  (#n:commercial_need)
  (#inv:inventory_snapshot)
  (#a:optimal_allocation n inv)
  (q:checked_quote n inv a) = {
  approval_attestation_id:string;
  approval_source:string;
  authority:sufficient_approval_level q;
  approval_valid_until_epoch:nat
}

type residency_clearance
  (#n:commercial_need)
  (#inv:inventory_snapshot)
  (a:optimal_allocation n inv)
  (workload:workload_class) = {
  residency_attestation_id:string;
  residency_source:string;
  all_allocated_zones_in_us:asserted_true;
  residency_valid_until_epoch:nat
}

let profile_matches_workload
  (p:purchase_profile)
  (workload:workload_class)
  : bool =
  match p, workload with
  | StandardPurchase, Confidential -> true
  | RegulatedPurchase, RegulatedUSHealthcare -> true
  | _, _ -> false

type purchase_evidence
  (p:purchase_profile)
  (r:purchase_context)
  (inv:inventory_snapshot)
  (a:optimal_allocation r.commercial inv)
  (q:checked_quote r.commercial inv a) = {
  budget:budget_reservation r.cost_center q;
  security:security_clearance q.vendor r.commercial.requested_region r.workload;
  business_approval:approval r.cost_center q;
  residency:option (residency_clearance a r.workload);
  profile_binding:squash (profile_matches_workload p r.workload);
  residency_obligation:squash (
    match p, residency with
    | StandardPurchase, None -> True
    | RegulatedPurchase, Some _ -> True
    | _, _ -> False)
}

type exact_quote_total
  (#n:commercial_need)
  (#inv:inventory_snapshot)
  (#a:optimal_allocation n inv)
  (q:checked_quote n inv a) =
  amount:nat{ amount = q.total_term_cents }

type purchase_order_ready
  (p:purchase_profile)
  (r:purchase_context)
  (inv:inventory_snapshot)
  (a:optimal_allocation r.commercial inv)
  (q:checked_quote r.commercial inv a) = {
  checked_evidence:purchase_evidence p r inv a q;
  checked_total_cents:exact_quote_total q;
  ready_for_atomic_commit:asserted_true
}

val compose_ready :
  p:purchase_profile ->
  r:purchase_context ->
  inv:inventory_snapshot ->
  a:optimal_allocation r.commercial inv ->
  q:checked_quote r.commercial inv a ->
  e:purchase_evidence p r inv a q ->
  Tot (purchase_order_ready p r inv a q)

let compose_ready p r inv a q e =
  { checked_evidence = e;
    checked_total_cents = q.total_term_cents;
    ready_for_atomic_commit = true }

(* A seller-certified offer and a buyer acceptance become one exact agreement.
 * A human or supervisory principal remains a separate, final authority. *)

type settled_agreement
  (g:buyer_goal)
  (c:public_contract)
  (p:purchase_profile)
  (r:purchase_context)
  (inv:inventory_snapshot)
  (a:optimal_allocation r.commercial inv)
  (q:checked_quote r.commercial inv a)
  (offer:provider_certified_offer c r.commercial inv a q) = {
  seller_offer:provider_certified_offer c r.commercial inv a q;
  buyer_acceptance:buyer_accepted_offer g c r.commercial inv a q offer;
  business_ready:purchase_order_ready p r inv a q
}

val settle :
  g:buyer_goal ->
  c:public_contract ->
  p:purchase_profile ->
  r:purchase_context ->
  inv:inventory_snapshot ->
  a:optimal_allocation r.commercial inv ->
  q:checked_quote r.commercial inv a ->
  offer:provider_certified_offer c r.commercial inv a q ->
  acceptance:buyer_accepted_offer g c r.commercial inv a q offer ->
  ready:purchase_order_ready p r inv a q ->
  Tot (settled_agreement g c p r inv a q offer)

let settle g c p r inv a q offer acceptance ready =
  { seller_offer = offer;
    buyer_acceptance = acceptance;
    business_ready = ready }

type supervisor_authorization
  (#g:buyer_goal)
  (#c:public_contract)
  (#p:purchase_profile)
  (#r:purchase_context)
  (#inv:inventory_snapshot)
  (#a:optimal_allocation r.commercial inv)
  (#q:checked_quote r.commercial inv a)
  (#offer:provider_certified_offer c r.commercial inv a q)
  (agreement:settled_agreement g c p r inv a q offer) = {
  supervisor_id:string;
  approved_settlement:asserted_true
}

type executable_agreement
  (g:buyer_goal)
  (c:public_contract)
  (p:purchase_profile)
  (r:purchase_context)
  (inv:inventory_snapshot)
  (a:optimal_allocation r.commercial inv)
  (q:checked_quote r.commercial inv a)
  (offer:provider_certified_offer c r.commercial inv a q) = {
  settlement:settled_agreement g c p r inv a q offer;
  supervisor:supervisor_authorization settlement
}
