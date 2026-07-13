module MissingResidency

open VerifiedCloudPurchasing
open VerifiedCloudPurchasing.Success

(* A regulated profile cannot be constructed with the no-residency branch. *)
let missing_residency_must_not_typecheck :
  purchase_evidence RegulatedPurchase regulated_context_100
    inventory_v1 allocation_100 quote_100 =
  { budget = regulated_budget_100;
    security = refreshed_security_100;
    business_approval = regulated_approval_100;
    residency = None;
    profile_binding = ();
    residency_obligation = () }

