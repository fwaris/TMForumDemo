module NonMinimalAllocation

open VerifiedCloudPurchasing
open VerifiedCloudPurchasing.Success

(* 20/30/30 is feasible for 80 GPUs but costs more than 16/34/30. *)
let feasible_but_costlier : allocation need_80 inventory_v1 =
  { bound_asset_sku = "H100";
    bound_term_months = 12;
    bound_inventory_snapshot_id = "inventory-v1";
    zone_a_count = 20;
    zone_b_count = 30;
    zone_c_count = 30 }

let false_optimality_must_not_typecheck :
  optimal_allocation need_80 inventory_v1 =
  feasible_but_costlier
