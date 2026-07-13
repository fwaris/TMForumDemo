module SkuIdentityReuse

open VerifiedCloudPurchasing
open VerifiedCloudPurchasing.Success

(* Quantity, term, region, inventory and the numerical optimum are unchanged;
 * only the requested asset identity changed. *)
let a100_need : commercial_need =
  { need_80 with asset_sku = "A100" }

let sku_reuse_must_not_typecheck : allocation a100_need inventory_v1 =
  expected_allocation_80

