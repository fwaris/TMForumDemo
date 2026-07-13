module AdmissionTokenWrongIntent

open ProviderIntentAdmission
open BroadcastProviderDemo.Success

(* Keep the same profile and intent name, but change one request fact.  The
 * exact-intent index still prevents relabeling the issued token. *)
let amended_intent =
  { success_intent with reporting_interval_minutes = Some 30 }

let relabeled_token_must_not_typecheck :
  admission_token selected_profile amended_intent =
  admission_token_for_demo

