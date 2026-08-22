package tmforum.mobility

import rego.v1

default allow := false

allow if {
  input.corridor == "Stadium District–Central Transit Hub"
  input.vehicleCount >= 1
  input.vehicleCount <= 80
  input.roadsideDeviceCount >= 1
  input.roadsideDeviceCount <= 120
  input.maxLatencyMs >= 15
  input.maxLatencyMs <= 40
  input.vehicleCount * (40 - input.maxLatencyMs) <= 1200
  input.reportingIntervalMinutes >= 1
  input.reportingIntervalMinutes <= 5
  input.preserveEmergencyTraffic
  not priority_without_mandate
}

priority_without_mandate if {
  input.transitPriorityCoordination
  not input.cityMandateId
}

# Deliberate boundary of this comparison lane: Rego checks the policy projection,
# not exact quote/evidence digests, ES256 identities, or mutual agreement authority.
