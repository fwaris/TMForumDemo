namespace Tmf921.IntentManagement.Api.Controllers

open Microsoft.AspNetCore.Mvc
open Tmf921.IntentManagement.Api

[<ApiController>]
[<Route("api/mobility/v1/agreements")>]
type MobilityController(store: IMobilityAgreementStore) =
    inherit ControllerBase()

    let error code message details = {| code = code; message = message; details = details |}

    member private this.Result(result: Result<MobilityAgreementView, MobilityProtocolError>, created: bool) : IActionResult =
        match result with
        | Ok value when created ->
            this.Response.Headers.Location <- ApiLinks.absolutePath this $"/api/mobility/v1/agreements/{value.taskId}"
            this.StatusCode(201, value) :> IActionResult
        | Ok value -> this.Ok(value) :> IActionResult
        | Error(MobilityNotFound id) -> this.NotFound(error "TASK_NOT_FOUND" $"Mobility task '{id}' was not found." [||]) :> IActionResult
        | Error(MobilityInvalid failures) -> this.Conflict(error "AGREEMENT_REJECTED" "The exact agreement obligations were not satisfied." (failures |> List.toArray)) :> IActionResult
        | Error(MobilityWrongState state) -> this.Conflict(error "INVALID_STATE" $"The requested action is invalid from state '{state}'." [||]) :> IActionResult
        | Error(MobilitySignatureRejected message) -> this.Conflict(error "SIGNATURE_REJECTED" message [||]) :> IActionResult
        | Error(MobilityReplayDetected id) -> this.Conflict(error "REPLAY_DETECTED" $"Signature '{id}' was already consumed." [||]) :> IActionResult
        | Error MobilityCapacityExhausted -> this.Conflict(error "CAPACITY_EXHAUSTED" "Corridor capacity is exhausted." [||]) :> IActionResult
        | Error(MobilityAlreadyCommitted id) -> this.Conflict(error "ALREADY_COMMITTED" $"Task '{id}' is already committed." [||]) :> IActionResult

    [<HttpGet>]
    member this.List() : IActionResult = this.Ok(store.List()) :> IActionResult

    [<HttpPost>]
    member this.Create([<FromBody>] request: MobilityProposalRequest) : IActionResult =
        if isNull (box request) then this.BadRequest(error "REQUEST_REQUIRED" "A mobility proposal is required." [||]) :> IActionResult
        else this.Result(store.Create request, true)

    [<HttpGet("{id}")>]
    member this.Get(id: string) : IActionResult =
        match store.TryGet id with
        | Some value -> this.Ok(value) :> IActionResult
        | None -> this.NotFound(error "TASK_NOT_FOUND" $"Mobility task '{id}' was not found." [||]) :> IActionResult

    [<HttpPost("{id}/verify")>]
    member this.Verify(id: string) = this.Result(store.Verify id, false)

    [<HttpPost("{id}/accept")>]
    member this.Accept(id: string) = this.Result(store.Accept id, false)

    [<HttpPost("{id}/commit")>]
    member this.Commit(id: string) = this.Result(store.Commit id, false)

    [<HttpPost("{id}/amendments")>]
    member this.Amend(id: string, [<FromBody>] request: MobilityAmendmentRequest) = this.Result(store.Amend(id, request), true)

    [<HttpPost("{id}/cancel")>]
    member this.Cancel(id: string) = this.Result(store.Cancel id, false)

[<ApiController>]
[<Route("api/mobility/v1/demo")>]
type MobilityDemoController(store: IMobilityAgreementStore) =
    inherit ControllerBase()

    [<HttpGet>]
    member this.Get() : IActionResult = this.Ok(store.Demo()) :> IActionResult

    [<HttpPost("reset")>]
    member this.Reset() : IActionResult =
        match store.ResetDemo() with
        | Ok value -> this.Ok(value) :> IActionResult
        | Error value -> this.StatusCode(500, {| code = "DEMO_RESET_FAILED"; details = $"{value}" |}) :> IActionResult
