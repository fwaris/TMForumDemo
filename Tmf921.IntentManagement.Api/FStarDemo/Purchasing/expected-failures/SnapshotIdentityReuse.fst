module SnapshotIdentityReuse

open VerifiedCloudPurchasing
open VerifiedCloudPurchasing.Success

(* Every operational inventory field is unchanged; only the authoritative
 * snapshot identity changed.  The old allocation still cannot be relabeled. *)
let reissued_inventory : inventory_snapshot =
  { inventory_v1 with snapshot_id = "inventory-v1-reissued" }

let snapshot_reuse_must_not_typecheck : allocation need_80 reissued_inventory =
  expected_allocation_80

