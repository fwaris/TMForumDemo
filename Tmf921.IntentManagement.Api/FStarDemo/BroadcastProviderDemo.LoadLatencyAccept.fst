module BroadcastProviderDemo.LoadLatencyAccept

open ProviderIntentAdmission
open TmForumTr292CommonCore

let load_latency_intent : raw_tm_intent =
  { intent_name = "DetroitStadiumLoadLatencyAccept";
    scenario_family = BroadcastFamily;
    target_name = Some "Detroit Stadium";
    target_kind = Some VenueTarget;
    service_class = Some "premium-5g-broadcast";
    event_month = Some "April";
    event_day = Some 25;
    event_year = Some 2026;
    start_hour = Some 18;
    end_hour = Some 22;
    timezone = Some "America/Detroit";
    primary_device_count = Some 240;
    auxiliary_endpoint_count = None;
    max_latency_ms = Some 30;
    reporting_interval_minutes = Some 60;
    immediate_degradation_alerts = true;
    safety_policy_declared = true;
    preserve_emergency_traffic = true;
    request_public_safety_preemption = false }

let selected_profile : profile =
  resolve_profile load_latency_intent

let measurable : measurable_intent load_latency_intent =
  mk_measurable load_latency_intent

let quantity_checked : quantity_checked_intent load_latency_intent =
  mk_quantity_checked load_latency_intent

let window_checked : window_checked_intent load_latency_intent =
  mk_window_checked load_latency_intent

let profiled : profiled_intent selected_profile load_latency_intent =
  mk_profiled selected_profile load_latency_intent

let capacity_checked : capacity_checked_intent selected_profile load_latency_intent =
  mk_capacity_checked selected_profile load_latency_intent

let latency_checked : latency_checked_intent selected_profile load_latency_intent =
  mk_latency_checked selected_profile load_latency_intent

let load_latency_checked : load_latency_checked_intent selected_profile load_latency_intent =
  mk_load_latency_checked selected_profile load_latency_intent

let policy_checked : policy_checked_intent selected_profile load_latency_intent =
  mk_policy_checked selected_profile load_latency_intent

let provider_checked : provider_checked_intent selected_profile load_latency_intent =
  compose_provider_evidence selected_profile load_latency_intent window_checked
    profiled capacity_checked latency_checked load_latency_checked policy_checked

let admission_token_for_demo : admission_token selected_profile load_latency_intent =
  issue_admission_token selected_profile load_latency_intent provider_checked
