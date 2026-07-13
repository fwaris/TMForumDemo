module StaleInventory

open VerifiedCloudPurchasing
open VerifiedCloudPurchasing.Success

(* Same request, different exact inventory snapshot.  Zone C lost one unit of
 * capacity, so the allocation checked against inventory_v1 cannot be reused. *)
let inventory_v2 : inventory_snapshot =
  { snapshot_id = "inventory-v2";
    inventory_region = USEast1;
    zone_a_permitted = true;
    zone_b_permitted = true;
    zone_c_permitted = true;
    capacity_a = 40;
    capacity_b = 50;
    capacity_c = 29;
    price_a_cents_per_month = 92000;
    price_b_cents_per_month = 90000;
    price_c_cents_per_month = 88000 }

let stale_allocation_must_not_typecheck : allocation need_80 inventory_v2 =
  allocation_80

