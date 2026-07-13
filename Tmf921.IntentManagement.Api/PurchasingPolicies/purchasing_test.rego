package purchasing_test

import rego.v1

import data.purchasing

base_input := {
	"evaluatedAt": 100,
	"request": {
		"quantity": 80,
		"months": 12,
		"region": "us-east-1",
		"workload": "Confidential",
		"profile": "standard",
	},
	"inventory": {"region": "us-east-1", "zones": [
		{"name": "us-east-1a", "region": "us-east-1", "capacity": 40, "pricePerGpuMonthCents": 92000, "permitted": true},
		{"name": "us-east-1b", "region": "us-east-1", "capacity": 50, "pricePerGpuMonthCents": 90000, "permitted": true},
		{"name": "us-east-1c", "region": "us-east-1", "capacity": 30, "pricePerGpuMonthCents": 88000, "permitted": true},
	]},
	"allocation": {"id": "a1", "zoneA": 16, "zoneB": 34, "zoneC": 30, "monthlyComputeCostCents": 7172000},
	"quote": {
		"id": "q1",
		"vendor": "Nimbus Compute",
		"computeTermCostCents": 86064000,
		"storageTermCostCents": 960000,
		"discountCents": 8606400,
		"discountBasisPoints": 1000,
		"totalCents": 78417600,
	},
	"evidence": {
		"budget": {"source": "Mock Budget Service", "quoteId": "q1", "amountCents": 80000000, "expiresAt": 200, "consumed": false},
		"security": {"source": "Mock Security Service", "vendor": "Nimbus Compute", "region": "us-east-1", "workload": "Confidential", "vendorRiskTier": 2, "encryptionApproved": true, "expiresAt": 200},
		"approval": {"quoteId": "q1", "roles": ["director", "finance"], "expiresAt": 200},
		"residency": {},
	},
}

test_q1_is_allowed if {
	purchasing.result with input as base_input
	purchasing.allow with input as base_input
}

test_more_expensive_plan_is_rejected if {
	expensive := object.union(base_input, {
		"allocation": {"id": "expensive", "zoneA": 20, "zoneB": 30, "zoneC": 30},
		"quote": object.union(base_input.quote, {
			"computeTermCostCents": 86400000,
			"discountCents": 8640000,
			"totalCents": 78720000,
		}),
	})
	not purchasing.allow with input as expensive
	some violation in purchasing.violations with input as expensive
	violation.code == "ALLOCATION_NOT_MINIMAL"
}

test_disallowed_zone_is_rejected if {
	disallowed_zone := object.union(base_input.inventory.zones[2], {"permitted": false})
	disallowed_inventory := object.union(base_input.inventory, {"zones": array.concat(array.slice(base_input.inventory.zones, 0, 2), [disallowed_zone])})
	disallowed := object.union(base_input, {"inventory": disallowed_inventory})
	not purchasing.allow with input as disallowed
	some violation in purchasing.violations with input as disallowed
	violation.code == "ALLOCATION_INFEASIBLE"
}

test_forged_monthly_cost_is_rejected if {
	forged_allocation := object.union(base_input.allocation, {"monthlyComputeCostCents": 1})
	forged := object.union(base_input, {"allocation": forged_allocation})
	not purchasing.allow with input as forged
	some violation in purchasing.violations with input as forged
	violation.code == "MONTHLY_COST_MISMATCH"
}

test_forged_discount_rate_is_rejected if {
	forged_quote := object.union(base_input.quote, {"discountBasisPoints": 0})
	forged := object.union(base_input, {"quote": forged_quote})
	not purchasing.allow with input as forged
	some violation in purchasing.violations with input as forged
	violation.code == "DISCOUNT_RATE_MISMATCH"
}

test_stale_budget_is_rejected if {
	stale_budget := object.union(base_input.evidence.budget, {"quoteId": "old-q"})
	stale_evidence := object.union(base_input.evidence, {"budget": stale_budget})
	stale := object.union(base_input, {"evidence": stale_evidence})
	not purchasing.allow with input as stale
	some violation in purchasing.violations with input as stale
	violation.code == "BUDGET_INVALID"
}

test_regulated_requires_residency if {
	regulated_request := object.union(base_input.request, {"profile": "regulated", "workload": "RegulatedUSHealthcare"})
	regulated_security := object.union(base_input.evidence.security, {"workload": "RegulatedUSHealthcare"})
	regulated_evidence := object.union(base_input.evidence, {"security": regulated_security})
	regulated := object.union(base_input, {"request": regulated_request, "evidence": regulated_evidence})
	not purchasing.allow with input as regulated
	some violation in purchasing.violations with input as regulated
	violation.code == "RESIDENCY_INVALID"
}
