module VerifiedCloudPurchasing.Success

open VerifiedCloudPurchasing

let inventory_v1 : inventory_snapshot =
  { snapshot_id = "inventory-v1";
    inventory_region = USEast1;
    zone_a_permitted = true;
    zone_b_permitted = true;
    zone_c_permitted = true;
    capacity_a = 40;
    capacity_b = 50;
    capacity_c = 30;
    price_a_cents_per_month = 92000;
    price_b_cents_per_month = 90000;
    price_c_cents_per_month = 88000 }

let need_80 : commercial_need =
  { asset_sku = "H100";
    requested_region = USEast1;
    quantity = 80;
    term_months = 12 }

let context_80 : purchase_context =
  { commercial = need_80;
    cost_center = "AI-42";
    workload = Confidential }

let expected_allocation_80 : allocation need_80 inventory_v1 =
  { bound_asset_sku = "H100";
    bound_term_months = 12;
    bound_inventory_snapshot_id = "inventory-v1";
    zone_a_count = 16;
    zone_b_count = 34;
    zone_c_count = 30 }

let allocation_80 : optimal_allocation need_80 inventory_v1 =
  allocate_feasible need_80 inventory_v1 expected_allocation_80

let allocator_returns_16_34_30 () : Lemma (
  allocate need_80 inventory_v1 = Some expected_allocation_80) =
  assert_norm (allocate need_80 inventory_v1 = Some expected_allocation_80)

let tco_80_is_exact : squash (
  compute_term_cost need_80 inventory_v1 allocation_80 = 86064000 /\
  storage_term_cost need_80 = 960000 /\
  discount_amount need_80 inventory_v1 allocation_80 = 8606400 /\
  total_term_cost need_80 inventory_v1 allocation_80 = 78417600) =
  ()

let quote_80 : checked_quote need_80 inventory_v1 allocation_80 =
  make_quote need_80 inventory_v1 allocation_80
    "quote-80-v1" "Nimbus Compute" 2000000000

let budget_80 : budget_reservation context_80.cost_center quote_80 =
  { reservation_id = "budget-80";
    reservation_source = "authoritative-budget-service";
    reserved_cents = 80000000;
    budget_valid_until_epoch = 2000000000;
    reservation_unconsumed = true }

let security_80 :
  security_clearance quote_80.vendor
    context_80.commercial.requested_region context_80.workload =
  { security_attestation_id = "security-confidential-v1";
    security_source = "authoritative-security-service";
    encryption_approved = true;
    risk_tier = 2;
    security_valid_until_epoch = 2000000000 }

let approval_80 : approval context_80.cost_center quote_80 =
  { approval_attestation_id = "director-finance-80";
    approval_source = "authoritative-approval-service";
    authority = DirectorAndFinance;
    approval_valid_until_epoch = 2000000000 }

let evidence_80 :
  purchase_evidence StandardPurchase context_80 inventory_v1 allocation_80 quote_80 =
  { budget = budget_80;
    security = security_80;
    business_approval = approval_80;
    residency = None;
    profile_binding = ();
    residency_obligation = () }

let ready_80 :
  purchase_order_ready StandardPurchase context_80 inventory_v1 allocation_80 quote_80 =
  compose_ready StandardPurchase context_80 inventory_v1 allocation_80 quote_80 evidence_80

let seller_public_contract : public_contract =
  { contract_id = "nimbus-h100-public-v1";
    contract_version = "1.0.0";
    seller = "Nimbus Compute";
    supported_asset_sku = "H100";
    supported_region = USEast1;
    minimum_quantity = 1;
    maximum_quantity = 120;
    required_zone_count = 3;
    minimum_zone_share_percent = 20;
    maximum_zone_share_percent = 50 }

let consumer_goal : buyer_goal =
  { goal_id = "buyer-ai42-goal-v1";
    required_asset_sku = "H100";
    required_region = USEast1;
    preferred_quantity = 100;
    minimum_acceptable_quantity = 80;
    required_term_months = 12;
    maximum_total_cents = 80000000 }

let seller_state_commitment :
  provider_state_commitment seller_public_contract inventory_v1 =
  { commitment_id = "provider-state-v1";
    committed_contract_id = seller_public_contract.contract_id;
    committed_snapshot_id = inventory_v1.snapshot_id;
    commitment_digest = "synthetic-private-state-commitment";
    checker_module_hash = "verified-model-hash" }

let certified_offer_80 :
  provider_certified_offer seller_public_contract need_80 inventory_v1 allocation_80 quote_80 =
  { state_commitment = seller_state_commitment;
    public_contract_binding = ();
    feasibility_and_optimality = () }

let buyer_acceptance_80 :
  buyer_accepted_offer consumer_goal seller_public_contract need_80 inventory_v1
    allocation_80 quote_80 certified_offer_80 = ()

let settled_80 :
  settled_agreement consumer_goal seller_public_contract StandardPurchase context_80
    inventory_v1 allocation_80 quote_80 certified_offer_80 =
  settle consumer_goal seller_public_contract StandardPurchase context_80 inventory_v1
    allocation_80 quote_80 certified_offer_80 buyer_acceptance_80 ready_80

let supervisor_80 : supervisor_authorization settled_80 =
  { supervisor_id = "human-supervisor";
    approved_settlement = true }

let executable_80 :
  executable_agreement consumer_goal seller_public_contract StandardPurchase context_80
    inventory_v1 allocation_80 quote_80 certified_offer_80 =
  { settlement = settled_80;
    supervisor = supervisor_80 }

let need_100 : commercial_need =
  { asset_sku = "H100";
    requested_region = USEast1;
    quantity = 100;
    term_months = 12 }

let context_100 : purchase_context =
  { commercial = need_100;
    cost_center = "AI-42";
    workload = Confidential }

let expected_allocation_100 : allocation need_100 inventory_v1 =
  { bound_asset_sku = "H100";
    bound_term_months = 12;
    bound_inventory_snapshot_id = "inventory-v1";
    zone_a_count = 20;
    zone_b_count = 50;
    zone_c_count = 30 }

let allocation_100 : optimal_allocation need_100 inventory_v1 =
  allocate_feasible need_100 inventory_v1 expected_allocation_100

let allocator_returns_20_50_30 () : Lemma (
  allocate need_100 inventory_v1 = Some expected_allocation_100) =
  assert_norm (allocate need_100 inventory_v1 = Some expected_allocation_100)

let tco_100_is_exact : squash (
  compute_term_cost need_100 inventory_v1 allocation_100 = 107760000 /\
  storage_term_cost need_100 = 1200000 /\
  discount_amount need_100 inventory_v1 allocation_100 = 10776000 /\
  total_term_cost need_100 inventory_v1 allocation_100 = 98184000) =
  assert_norm (
    compute_term_cost need_100 inventory_v1 allocation_100 = 107760000 /\
    storage_term_cost need_100 = 1200000 /\
    discount_amount need_100 inventory_v1 allocation_100 = 10776000 /\
    total_term_cost need_100 inventory_v1 allocation_100 = 98184000);
  ()

let quote_100 : checked_quote need_100 inventory_v1 allocation_100 =
  make_quote need_100 inventory_v1 allocation_100
    "quote-100-v2" "Nimbus Compute" 2000000000

let buyer_rejects_100_on_delegated_cap : squash (
  buyer_accepts consumer_goal need_100 quote_100 = false) =
  ()

let budget_100 : budget_reservation context_100.cost_center quote_100 =
  { reservation_id = "budget-100";
    reservation_source = "authoritative-budget-service";
    reserved_cents = 100000000;
    budget_valid_until_epoch = 2000000000;
    reservation_unconsumed = true }

(* Security is indexed only by vendor, region and workload, so it composes
 * unchanged after quantity, allocation, quote, budget and approval change. *)
let reused_security_100 :
  security_clearance quote_100.vendor
    context_100.commercial.requested_region context_100.workload =
  security_80

let approval_100 : approval context_100.cost_center quote_100 =
  { approval_attestation_id = "vp-finance-100";
    approval_source = "authoritative-approval-service";
    authority = VicePresidentAndFinance;
    approval_valid_until_epoch = 2000000000 }

let evidence_100 :
  purchase_evidence StandardPurchase context_100 inventory_v1 allocation_100 quote_100 =
  { budget = budget_100;
    security = reused_security_100;
    business_approval = approval_100;
    residency = None;
    profile_binding = ();
    residency_obligation = () }

let ready_100 :
  purchase_order_ready StandardPurchase context_100 inventory_v1 allocation_100 quote_100 =
  compose_ready StandardPurchase context_100 inventory_v1 allocation_100 quote_100 evidence_100

(* Workload extension: commercial, allocation, quote, budget and approval
 * witnesses remain reusable; security changes and residency becomes required. *)
let regulated_context_100 : purchase_context =
  { commercial = need_100;
    cost_center = "AI-42";
    workload = RegulatedUSHealthcare }

let refreshed_security_100 :
  security_clearance quote_100.vendor
    regulated_context_100.commercial.requested_region
    regulated_context_100.workload =
  { security_attestation_id = "security-healthcare-v2";
    security_source = "authoritative-security-service";
    encryption_approved = true;
    risk_tier = 1;
    security_valid_until_epoch = 2000000000 }

let residency_100 :
  residency_clearance allocation_100 regulated_context_100.workload =
  { residency_attestation_id = "residency-us-v1";
    residency_source = "authoritative-residency-service";
    all_allocated_zones_in_us = true;
    residency_valid_until_epoch = 2000000000 }

let regulated_budget_100 :
  budget_reservation regulated_context_100.cost_center quote_100 =
  budget_100

let regulated_approval_100 :
  approval regulated_context_100.cost_center quote_100 =
  approval_100

let regulated_evidence_100 :
  purchase_evidence RegulatedPurchase regulated_context_100
    inventory_v1 allocation_100 quote_100 =
  { budget = regulated_budget_100;
    security = refreshed_security_100;
    business_approval = regulated_approval_100;
    residency = Some residency_100;
    profile_binding = ();
    residency_obligation = () }

let regulated_ready_100 :
  purchase_order_ready RegulatedPurchase regulated_context_100
    inventory_v1 allocation_100 quote_100 =
  compose_ready RegulatedPurchase regulated_context_100 inventory_v1
    allocation_100 quote_100 regulated_evidence_100
