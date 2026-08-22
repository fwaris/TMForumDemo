module VerifiedMobilityAgreement

type mobility_contract = {
  corridor: string;
  start_epoch: nat;
  end_epoch: nat;
  vehicle_count: nat;
  roadside_device_count: nat;
  max_latency_ms: nat;
  reporting_interval_minutes: nat;
  preserve_emergency_traffic: bool;
  transit_priority_coordination: bool
}

let four_hours_seconds : nat = 14400

let contract_admissible (c: mobility_contract) : Type0 =
  c.corridor = "Stadium District–Central Transit Hub" /\
  c.end_epoch = c.start_epoch + four_hours_seconds /\
  c.vehicle_count >= 1 /\ c.vehicle_count <= 80 /\
  c.roadside_device_count >= 1 /\ c.roadside_device_count <= 120 /\
  c.max_latency_ms >= 15 /\ c.max_latency_ms <= 40 /\
  c.vehicle_count `op_Multiply` (40 - c.max_latency_ms) <= 1200 /\
  c.reporting_interval_minutes >= 1 /\ c.reporting_interval_minutes <= 5 /\
  c.preserve_emergency_traffic = true

type positive_revision = n:nat{ n >= 1 }
type asserted_true = b:bool{ b = true }

type service_proposal (c: mobility_contract) = {
  revision: positive_revision;
  admissibility: squash (contract_admissible c)
}

type fixed_price = n:nat{ n = 80000 }
type vehicle_price (c:mobility_contract) =
  n:nat{ n = c.vehicle_count `op_Multiply` 4 `op_Multiply` 3000 }
type endpoint_price (c:mobility_contract) =
  n:nat{ n = c.roadside_device_count `op_Multiply` 4 `op_Multiply` 300 }
type exact_total (c:mobility_contract) =
  n:nat{ n = 80000 + c.vehicle_count `op_Multiply` 4 `op_Multiply` 3000 + c.roadside_device_count `op_Multiply` 4 `op_Multiply` 300 }

type checked_quote (c: mobility_contract) = {
  quote_id: string;
  fixed_cents: fixed_price;
  vehicle_hour_cents: vehicle_price c;
  endpoint_hour_cents: endpoint_price c;
  total_cents: exact_total c;
  quote_valid_until_epoch: nat
}

type enough_budget (#c:mobility_contract) (q:checked_quote c) =
  n:nat{ n >= q.total_cents }

type mandate_state (required:bool) =
  b:bool{ b = required }

type provider_commitment
  (c: mobility_contract)
  (p: service_proposal c)
  (q: checked_quote c) = {
  capacity_current: asserted_true;
  safety_current: asserted_true;
  quote_current: asserted_true;
  budget_current: asserted_true;
  budget_reserved_cents: enough_budget q;
  mandate_current: mandate_state c.transit_priority_coordination;
  provider_signature_valid: asserted_true;
  evidence_valid_until_epoch: nat
}

type evaluation_time
  (#c:mobility_contract)
  (#p:service_proposal c)
  (#q:checked_quote c)
  (provider:provider_commitment c p q) =
  n:nat{ n < q.quote_valid_until_epoch /\ n < provider.evidence_valid_until_epoch }

type checked_offer
  (c: mobility_contract)
  (p: service_proposal c)
  (q: checked_quote c) = {
  provider: provider_commitment c p q;
  evaluated_at_epoch: evaluation_time provider
}

type consumer_acceptance
  (c: mobility_contract)
  (p: service_proposal c)
  (q: checked_quote c)
  (o: checked_offer c p q) = {
  accepted_offer_digest: string;
  consumer_signature_valid: asserted_true
}

type mutual_agreement
  (c: mobility_contract)
  (p: service_proposal c)
  (q: checked_quote c) = {
  offer: checked_offer c p q;
  acceptance: consumer_acceptance c p q offer
}

type exact_vehicle_count (c:mobility_contract) = n:nat{ n = c.vehicle_count }
type exact_charge (#c:mobility_contract) (q:checked_quote c) = n:nat{ n = q.total_cents }

type service_reservation
  (c: mobility_contract)
  (p: service_proposal c)
  (q: checked_quote c) = {
  agreement: mutual_agreement c p q;
  committed_once: asserted_true;
  reserved_vehicle_count: exact_vehicle_count c;
  charged_cents: exact_charge q
}

let compose_agreement
  (c: mobility_contract)
  (p: service_proposal c)
  (q: checked_quote c)
  (o: checked_offer c p q)
  (a: consumer_acceptance c p q o)
  : mutual_agreement c p q =
  { offer = o; acceptance = a }

let commit
  (c: mobility_contract)
  (p: service_proposal c)
  (q: checked_quote c)
  (a: mutual_agreement c p q)
  : service_reservation c p q =
  { agreement = a;
    committed_once = true;
    reserved_vehicle_count = c.vehicle_count;
    charged_cents = q.total_cents }
