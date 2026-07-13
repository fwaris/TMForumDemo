module ForgedQuoteTotal

open VerifiedCloudPurchasing
open VerifiedCloudPurchasing.Success

(* Every line is derived from the exact allocation; a hand-written total that
 * is off by one cent is rejected. *)
let forged_quote_must_not_typecheck :
  checked_quote need_80 inventory_v1 allocation_80 =
  { quote_id = "forged";
    vendor = "Nimbus Compute";
    valid_until_epoch = 2000000000;
    compute_term_cents = 86064000;
    storage_term_cents = 960000;
    discount_basis_points = 1000;
    discount_cents = 8606400;
    total_term_cents = 78417601 }

