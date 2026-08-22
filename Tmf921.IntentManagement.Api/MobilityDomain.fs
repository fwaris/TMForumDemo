namespace Tmf921.IntentManagement.Api

open System
open System.Security.Cryptography
open System.Text

[<CLIMutable>]
type MobilityProposalRequest =
    { corridor: string
      serviceStart: DateTimeOffset
      serviceEnd: DateTimeOffset
      vehicleCount: int
      roadsideDeviceCount: int
      maxLatencyMs: int
      reportingIntervalMinutes: int
      preserveEmergencyTraffic: bool
      transitPriorityCoordination: bool
      budgetReservationCents: int64
      cityMandateId: string }

[<CLIMutable>]
type MobilityAmendmentRequest =
    { vehicleCount: Nullable<int>
      transitPriorityCoordination: Nullable<bool>
      budgetReservationCents: Nullable<int64>
      cityMandateId: string }

type MobilityTerms =
    { Corridor: string
      ServiceStart: DateTimeOffset
      ServiceEnd: DateTimeOffset
      VehicleCount: int
      RoadsideDeviceCount: int
      MaxLatencyMs: int
      ReportingIntervalMinutes: int
      PreserveEmergencyTraffic: bool
      TransitPriorityCoordination: bool }

type MobilityQuote =
    { Id: string
      TermsDigest: string
      FixedCents: int64
      VehicleHourCents: int64
      EndpointHourCents: int64
      TotalCents: int64
      ExpiresAt: DateTimeOffset }

[<RequireQualifiedAccess>]
type MobilityEvidenceKind =
    | Capacity
    | Safety
    | Quote
    | Budget
    | CityMandate

type MobilityEvidence =
    { Id: string
      Kind: MobilityEvidenceKind
      SubjectDigest: string
      Source: string
      ExpiresAt: DateTimeOffset
      AmountCents: int64 option }

type MobilityEvidenceBundle =
    { Capacity: MobilityEvidence
      Safety: MobilityEvidence
      Quote: MobilityEvidence
      Budget: MobilityEvidence
      CityMandate: MobilityEvidence option }

type MobilityEnvelopeSignature =
    { Id: string
      Algorithm: string
      KeyId: string
      Role: string
      PayloadDigest: string
      Nonce: string
      IssuedAt: DateTimeOffset
      ExpiresAt: DateTimeOffset
      Value: string }

type MobilityOffer =
    { TaskId: string
      ContextId: string
      Revision: int
      Terms: MobilityTerms
      TermsDigest: string
      Quote: MobilityQuote
      Evidence: MobilityEvidenceBundle
      ProviderSignature: MobilityEnvelopeSignature
      IssuedAt: DateTimeOffset
      ExpiresAt: DateTimeOffset }

type MobilityProofCheckResult =
    { Accepted: bool
      GeneratedModule: string
      CheckerOutput: string
      CheckerVersion: string
      Issues: string list
      ModuleHash: string
      ModelHash: string }

type IMobilityProofChecker =
    abstract member Check: DateTimeOffset * MobilityOffer -> MobilityProofCheckResult

type CheckedMobilityOfferPayload =
    { Offer: MobilityOffer
      Proof: MobilityProofCheckResult }

/// The constructor is private: protocol code can only receive this capability
/// after the proof checker has accepted the exact offer revision.
type CheckedMobilityOffer = private CheckedMobilityOffer of CheckedMobilityOfferPayload

[<RequireQualifiedAccess>]
module MobilityCheckedOffer =
    let tryCreate offer proof =
        if proof.Accepted then
            Ok(CheckedMobilityOffer { Offer = offer; Proof = proof })
        else
            Error proof.Issues

    let payload (CheckedMobilityOffer value) = value

type MobilityConsumerAcceptance =
    { TaskId: string
      ContextId: string
      Revision: int
      OfferDigest: string
      Signature: MobilityEnvelopeSignature
      AcceptedAt: DateTimeOffset }

type MobilityAgreement =
    { CheckedOffer: CheckedMobilityOffer
      Acceptance: MobilityConsumerAcceptance }

type MobilityReservation =
    { Id: string
      TaskId: string
      ContextId: string
      Revision: int
      Corridor: string
      VehicleCount: int
      RoadsideDeviceCount: int
      TotalCents: int64
      ContractDigest: string
      CommittedAt: DateTimeOffset }

type MobilityFailure =
    { code: string
      message: string
      evidenceKind: string option }

[<RequireQualifiedAccess>]
module MobilityCatalog =
    [<Literal>]
    let Corridor = "Stadium District–Central Transit Hub"

    [<Literal>]
    let ConsumerAgent = "Metro City Fleet Agent"

    [<Literal>]
    let ProviderAgent = "CivicLink Connectivity Agent"

    [<Literal>]
    let ExtensionUri = "urn:tmforum-demo:a2a:proof-checked-mobility-agreement:v1"

    [<Literal>]
    let SkillId = "proof-checked-transit-connectivity"

    let fixedNow = DateTimeOffset(2026, 8, 21, 13, 0, 0, TimeSpan.Zero)

    let initialRequest () =
        { corridor = Corridor
          serviceStart = DateTimeOffset(2026, 9, 18, 16, 0, 0, TimeSpan.FromHours(-4.0))
          serviceEnd = DateTimeOffset(2026, 9, 18, 20, 0, 0, TimeSpan.FromHours(-4.0))
          vehicleCount = 40
          roadsideDeviceCount = 60
          maxLatencyMs = 25
          reportingIntervalMinutes = 5
          preserveEmergencyTraffic = true
          transitPriorityCoordination = false
          budgetReservationCents = 650_000L
          cityMandateId = null }

[<RequireQualifiedAccess>]
module MobilityDigest =
    let sha256 (value: string) =
        value
        |> Encoding.UTF8.GetBytes
        |> SHA256.HashData
        |> Convert.ToHexString
        |> fun value -> value.ToLowerInvariant()

    let short (value: string) = value.Substring(0, min 16 value.Length)

    let terms (terms: MobilityTerms) =
        String.concat
            "|"
            [ $"corridor={terms.Corridor}"
              $"start={terms.ServiceStart.ToUniversalTime():O}"
              $"end={terms.ServiceEnd.ToUniversalTime():O}"
              $"vehicles={terms.VehicleCount}"
              $"devices={terms.RoadsideDeviceCount}"
              $"latency={terms.MaxLatencyMs}"
              $"reporting={terms.ReportingIntervalMinutes}"
              $"emergency={terms.PreserveEmergencyTraffic}"
              $"priority={terms.TransitPriorityCoordination}" ]
        |> sha256

    let capacitySubject (value: MobilityTerms) =
        $"corridor={value.Corridor}|start={value.ServiceStart.ToUniversalTime():O}|end={value.ServiceEnd.ToUniversalTime():O}|vehicles={value.VehicleCount}|devices={value.RoadsideDeviceCount}|latency={value.MaxLatencyMs}|reporting={value.ReportingIntervalMinutes}|inventory=metro-connectivity-v1"
        |> sha256

    let safetySubject (terms: MobilityTerms) =
        $"corridor={terms.Corridor}|start={terms.ServiceStart.ToUniversalTime():O}|end={terms.ServiceEnd.ToUniversalTime():O}|emergency={terms.PreserveEmergencyTraffic}|priority={terms.TransitPriorityCoordination}"
        |> sha256

    let commercialSubject (terms: MobilityTerms) =
        let hours = int (terms.ServiceEnd.Subtract(terms.ServiceStart).TotalHours)
        $"vehicles={terms.VehicleCount}|devices={terms.RoadsideDeviceCount}|hours={hours}"
        |> sha256

    let quote (quote: MobilityQuote) =
        $"id={quote.Id}|terms={quote.TermsDigest}|fixed={quote.FixedCents}|vehicle={quote.VehicleHourCents}|endpoint={quote.EndpointHourCents}|total={quote.TotalCents}|expires={quote.ExpiresAt.ToUniversalTime():O}"
        |> sha256

    let budgetSubject quoteDigest = $"department=metro-fleet|quote={quoteDigest}" |> sha256

    let mandateSubject (terms: MobilityTerms) =
        $"corridor={terms.Corridor}|start={terms.ServiceStart.ToUniversalTime():O}|end={terms.ServiceEnd.ToUniversalTime():O}|priority={terms.TransitPriorityCoordination}"
        |> sha256

    let offer (offer: MobilityOffer) =
        let mandateId = offer.Evidence.CityMandate |> Option.map _.Id |> Option.defaultValue "none"
        $"task={offer.TaskId}|context={offer.ContextId}|revision={offer.Revision}|terms={offer.TermsDigest}|quote={quote offer.Quote}|capacity={offer.Evidence.Capacity.Id}|safety={offer.Evidence.Safety.Id}|budget={offer.Evidence.Budget.Id}|mandate={mandateId}"
        |> sha256

    let signaturePayload taskId contextId revision role payloadDigest nonce (issuedAt: DateTimeOffset) (expiresAt: DateTimeOffset) =
        $"task={taskId}|context={contextId}|revision={revision}|role={role}|payload={payloadDigest}|nonce={nonce}|issued={issuedAt.ToUniversalTime():O}|expires={expiresAt.ToUniversalTime():O}"

[<RequireQualifiedAccess>]
module MobilityPricing =
    let calculate (now: DateTimeOffset) (terms: MobilityTerms) =
        let hours = int64 (terms.ServiceEnd.Subtract(terms.ServiceStart).TotalHours)
        let fixedCents = 80_000L
        let vehicleHourCents = int64 terms.VehicleCount * hours * 3_000L
        let endpointHourCents = int64 terms.RoadsideDeviceCount * hours * 300L
        let total = fixedCents + vehicleHourCents + endpointHourCents
        let digest = MobilityDigest.commercialSubject terms

        { Id = "quote-" + MobilityDigest.short (MobilityDigest.sha256 $"{digest}|{total}")
          TermsDigest = digest
          FixedCents = fixedCents
          VehicleHourCents = vehicleHourCents
          EndpointHourCents = endpointHourCents
          TotalCents = total
          ExpiresAt = now.AddMinutes(30.0) }

[<RequireQualifiedAccess>]
module MobilityRules =
    let validateTerms (terms: MobilityTerms) =
        [ if terms.Corridor <> MobilityCatalog.Corridor then
              { code = "UNSUPPORTED_CORRIDOR"; message = "The requested corridor is outside CivicLink's Metro City service area."; evidenceKind = Some "capacity" }
          if terms.ServiceStart >= terms.ServiceEnd || terms.ServiceEnd.Subtract(terms.ServiceStart) <> TimeSpan.FromHours(4.0) then
              { code = "INVALID_WINDOW"; message = "The synthetic service window must be exactly four hours."; evidenceKind = Some "capacity" }
          if terms.VehicleCount < 1 || terms.VehicleCount > 80 then
              { code = "VEHICLE_CAPACITY"; message = "Vehicle count must be between 1 and 80."; evidenceKind = Some "capacity" }
          if terms.RoadsideDeviceCount < 1 || terms.RoadsideDeviceCount > 120 then
              { code = "DEVICE_CAPACITY"; message = "Roadside device count must be between 1 and 120."; evidenceKind = Some "capacity" }
          if terms.MaxLatencyMs < 15 || terms.MaxLatencyMs > 40 then
              { code = "LATENCY_BOUND"; message = "Maximum latency must be between 15 and 40 ms."; evidenceKind = Some "capacity" }
          if terms.VehicleCount * (40 - terms.MaxLatencyMs) > 1200 then
              { code = "RADIO_PRESSURE"; message = "The vehicle/latency combination exceeds corridor radio capacity."; evidenceKind = Some "capacity" }
          if terms.ReportingIntervalMinutes < 1 || terms.ReportingIntervalMinutes > 5 then
              { code = "REPORTING_BOUND"; message = "Reporting interval must be between one and five minutes."; evidenceKind = Some "safety" }
          if not terms.PreserveEmergencyTraffic then
              { code = "EMERGENCY_PREEMPTION"; message = "Emergency traffic preservation is mandatory."; evidenceKind = Some "safety" } ]

    let validateEvidence (now: DateTimeOffset) (offer: MobilityOffer) =
        let quoteDigest = MobilityDigest.quote offer.Quote
        [ if offer.TermsDigest <> MobilityDigest.terms offer.Terms then
              { code = "STALE_TERMS_DIGEST"; message = "The offer is not bound to its exact terms."; evidenceKind = None }
          if offer.Quote.TermsDigest <> MobilityDigest.commercialSubject offer.Terms then
              { code = "STALE_QUOTE"; message = "The quote belongs to another commercial projection."; evidenceKind = Some "quote" }
          if offer.Evidence.Capacity.SubjectDigest <> MobilityDigest.capacitySubject offer.Terms then
              { code = "STALE_CAPACITY"; message = "Capacity evidence belongs to another revision."; evidenceKind = Some "capacity" }
          if offer.Evidence.Safety.SubjectDigest <> MobilityDigest.safetySubject offer.Terms then
              { code = "STALE_SAFETY"; message = "Safety evidence belongs to another safety policy projection."; evidenceKind = Some "safety" }
          if offer.Evidence.Quote.SubjectDigest <> quoteDigest then
              { code = "STALE_QUOTE_EVIDENCE"; message = "Quote evidence is not bound to the exact quote."; evidenceKind = Some "quote" }
          if offer.Evidence.Budget.SubjectDigest <> MobilityDigest.budgetSubject quoteDigest then
              { code = "STALE_BUDGET"; message = "Budget evidence belongs to another quote."; evidenceKind = Some "budget" }
          if offer.Evidence.Budget.AmountCents |> Option.defaultValue 0L < offer.Quote.TotalCents then
              { code = "INSUFFICIENT_BUDGET"; message = "The budget reservation is below the exact quoted total."; evidenceKind = Some "budget" }
          if offer.Terms.TransitPriorityCoordination then
              match offer.Evidence.CityMandate with
              | None ->
                  { code = "MISSING_CITY_MANDATE"; message = "Transit-priority coordination requires a Metro City mandate."; evidenceKind = Some "cityMandate" }
              | Some mandate when mandate.SubjectDigest <> MobilityDigest.mandateSubject offer.Terms ->
                  { code = "STALE_CITY_MANDATE"; message = "The city mandate is not bound to this corridor and window."; evidenceKind = Some "cityMandate" }
              | _ -> ()
          for evidence in
              [ yield offer.Evidence.Capacity
                yield offer.Evidence.Safety
                yield offer.Evidence.Quote
                yield offer.Evidence.Budget
                yield! offer.Evidence.CityMandate |> Option.toList ] do
              if evidence.ExpiresAt <= now then
                  { code = "EXPIRED_EVIDENCE"; message = $"{evidence.Kind} evidence has expired."; evidenceKind = Some(string evidence.Kind) } ]

type MobilitySigner(keyId: string) =
    let key = ECDsa.Create(ECCurve.NamedCurves.nistP256)

    let base64Url (bytes: byte array) =
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')

    member _.Sign(taskId, contextId, revision, role, payloadDigest, now: DateTimeOffset, expiresAt: DateTimeOffset) =
        let nonce = Guid.NewGuid().ToString("N")
        let payload = MobilityDigest.signaturePayload taskId contextId revision role payloadDigest nonce now expiresAt
        let value = key.SignData(Encoding.UTF8.GetBytes payload, HashAlgorithmName.SHA256) |> base64Url

        { Id = "sig-" + MobilityDigest.short (MobilityDigest.sha256 $"{payload}|{value}")
          Algorithm = "ES256"
          KeyId = keyId
          Role = role
          PayloadDigest = payloadDigest
          Nonce = nonce
          IssuedAt = now
          ExpiresAt = expiresAt
          Value = value }

    member _.Verify(taskId, contextId, revision, expectedRole, expectedDigest, now: DateTimeOffset, signature: MobilityEnvelopeSignature) =
        if signature.Algorithm <> "ES256"
           || signature.KeyId <> keyId
           || signature.Role <> expectedRole
           || signature.PayloadDigest <> expectedDigest
           || signature.ExpiresAt <= now then
            false
        else
            let payload =
                MobilityDigest.signaturePayload taskId contextId revision expectedRole expectedDigest signature.Nonce signature.IssuedAt signature.ExpiresAt

            let padded = signature.Value.Replace('-', '+').Replace('_', '/')
            let padded = padded + String('=', (4 - padded.Length % 4) % 4)

            try
                key.VerifyData(Encoding.UTF8.GetBytes payload, Convert.FromBase64String padded, HashAlgorithmName.SHA256)
            with _ ->
                false
