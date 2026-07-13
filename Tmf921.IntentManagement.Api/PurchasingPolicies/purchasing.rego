package purchasing

import rego.v1

default allow := false

zone_a := input.inventory.zones[0]
zone_b := input.inventory.zones[1]
zone_c := input.inventory.zones[2]

candidate := input.allocation

allocation_sum(a, b, c) := (a + b) + c

monthly_cost(a, b, c) := ((a * zone_a.pricePerGpuMonthCents) + (b * zone_b.pricePerGpuMonthCents)) + (c * zone_c.pricePerGpuMonthCents)

feasible(a, b, c) if {
	requested := input.request.quantity
	allocation_sum(a, b, c) == requested
	a > 0
	b > 0
	c > 0
	a <= zone_a.capacity
	b <= zone_b.capacity
	c <= zone_c.capacity
	zone_a.permitted == true
	zone_b.permitted == true
	zone_c.permitted == true
	startswith(zone_a.name, input.request.region)
	startswith(zone_b.name, input.request.region)
	startswith(zone_c.name, input.request.region)
	5 * a >= requested
	5 * b >= requested
	5 * c >= requested
	2 * a <= requested
	2 * b <= requested
	2 * c <= requested
	input.inventory.region == input.request.region
}

candidate_feasible if {
	feasible(candidate.zoneA, candidate.zoneB, candidate.zoneC)
}

cheaper_feasible_allocation if {
	some a in numbers.range(0, zone_a.capacity)
	some b in numbers.range(0, zone_b.capacity)
	c := (input.request.quantity - a) - b
	c >= 0
	feasible(a, b, c)
	monthly_cost(a, b, c) < monthly_cost(candidate.zoneA, candidate.zoneB, candidate.zoneC)
}

candidate_optimal if {
	candidate_feasible
	not cheaper_feasible_allocation
}

expected_compute_term_cost := monthly_cost(candidate.zoneA, candidate.zoneB, candidate.zoneC) * input.request.months

expected_storage_term_cost := (input.request.quantity * input.request.months) * 1000

discount_eligible if {
	input.request.quantity >= 50
	input.request.months >= 12
}

expected_discount := floor((expected_compute_term_cost * 1000) / 10000) if {
	discount_eligible
}

expected_discount := 0 if {
	not discount_eligible
}

expected_total := (expected_compute_term_cost + expected_storage_term_cost) - expected_discount

expected_discount_basis_points := 1000 if {
	discount_eligible
}

expected_discount_basis_points := 0 if {
	not discount_eligible
}

required_approval_roles := {"manager"} if {
	expected_total <= 10000000
}

required_approval_roles := {"director", "finance"} if {
	expected_total > 10000000
	expected_total <= 90000000
}

required_approval_roles := {"vp", "finance"} if {
	expected_total > 90000000
}

provided_approval_roles := {role |
	input.evidence.approval.quoteId == input.quote.id
	some provided_role in input.evidence.approval.roles
	role := lower(provided_role)
}

approvals_sufficient if {
	required_approval_roles <= provided_approval_roles
	input.evidence.approval.expiresAt >= input.evaluatedAt
}

budget_valid if {
	endswith(input.evidence.budget.source, "Budget Service")
	input.evidence.budget.quoteId == input.quote.id
	input.evidence.budget.amountCents >= expected_total
	input.evidence.budget.expiresAt >= input.evaluatedAt
	input.evidence.budget.consumed == false
}

security_valid if {
	endswith(input.evidence.security.source, "Security Service")
	input.evidence.security.vendor == input.quote.vendor
	input.evidence.security.region == input.request.region
	input.evidence.security.workload == input.request.workload
	input.evidence.security.vendorRiskTier <= 2
	input.evidence.security.encryptionApproved == true
	input.evidence.security.expiresAt >= input.evaluatedAt
}

residency_valid if {
	lower(input.request.profile) == "standard"
}

residency_valid if {
	lower(input.request.profile) in {"regulated", "regulatedus"}
	endswith(input.evidence.residency.source, "Residency Service")
	input.evidence.residency.workload == input.request.workload
	input.evidence.residency.region == input.request.region
	input.evidence.residency.allocationId == input.allocation.id
	input.evidence.residency.expiresAt >= input.evaluatedAt
}

violations contains {"code": "ALLOCATION_INFEASIBLE", "message": "The allocation violates quantity, capacity, concentration, or region constraints."} if {
	not candidate_feasible
}

violations contains {"code": "ALLOCATION_NOT_MINIMAL", "message": "A lower-cost feasible allocation exists for this inventory snapshot."} if {
	candidate_feasible
	not candidate_optimal
}

violations contains {"code": "MONTHLY_COST_MISMATCH", "message": "The allocation's monthly cost is not derived from its zone counts and prices."} if {
	input.allocation.monthlyComputeCostCents != monthly_cost(candidate.zoneA, candidate.zoneB, candidate.zoneC)
}

violations contains {"code": "COMPUTE_COST_MISMATCH", "message": "The compute term cost is not derived from the allocation and zone prices."} if {
	input.quote.computeTermCostCents != expected_compute_term_cost
}

violations contains {"code": "STORAGE_COST_MISMATCH", "message": "The storage term cost is not derived from quantity, term, and storage rates."} if {
	input.quote.storageTermCostCents != expected_storage_term_cost
}

violations contains {"code": "DISCOUNT_MISMATCH", "message": "The discount does not match the volume-and-term policy."} if {
	input.quote.discountCents != expected_discount
}

violations contains {"code": "DISCOUNT_RATE_MISMATCH", "message": "The quoted basis-point rate does not match the volume-and-term policy."} if {
	input.quote.discountBasisPoints != expected_discount_basis_points
}

violations contains {"code": "TOTAL_MISMATCH", "message": "The total is not compute plus storage minus discount."} if {
	input.quote.totalCents != expected_total
}

violations contains {"code": "BUDGET_INVALID", "message": "No active authoritative budget reservation covers this quote."} if {
	not budget_valid
}

violations contains {"code": "SECURITY_INVALID", "message": "The security clearance is missing, stale, or inconsistent with the request."} if {
	not security_valid
}

violations contains {"code": "APPROVAL_INSUFFICIENT", "message": "The quote-bound approval roles do not meet the computed authority threshold."} if {
	not approvals_sufficient
}

violations contains {"code": "RESIDENCY_INVALID", "message": "The regulated purchase lacks allocation-bound residency evidence."} if {
	not residency_valid
}

allow if {
	count(violations) == 0
}

result := {
	"allow": allow,
	"violations": violations,
	"candidateFeasible": candidate_feasible,
	"candidateOptimal": candidate_optimal,
	"computed": {
		"computeTermCostCents": expected_compute_term_cost,
		"storageTermCostCents": expected_storage_term_cost,
		"discountCents": expected_discount,
		"totalCents": expected_total,
	},
	"requiredApprovalRoles": required_approval_roles,
	"inputDigest": input.quote.id,
	"policyRevision": "2026-07-10.verified-allocation.v1",
}
