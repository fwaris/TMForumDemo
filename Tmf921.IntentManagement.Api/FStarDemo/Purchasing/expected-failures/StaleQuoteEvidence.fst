module StaleQuoteEvidence

open VerifiedCloudPurchasing
open VerifiedCloudPurchasing.Success

(* The reservation is indexed by quote_80 and cannot discharge quote_100. *)
let stale_budget_must_not_typecheck :
  budget_reservation context_100.cost_center quote_100 =
  budget_80

