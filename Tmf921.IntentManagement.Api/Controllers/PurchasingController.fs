namespace Tmf921.IntentManagement.Api.Controllers

open System
open Microsoft.AspNetCore.Mvc
open Tmf921.IntentManagement.Api

[<ApiController>]
[<Route(ApiRouteTemplates.PurchasingSessionCollection)>]
type PurchasingController(store: IPurchasingSessionStore) =
    inherit ControllerBase()

    let errorPayload code message details =
        {| code = code
           message = message
           details = details |}

    [<HttpPost>]
    member this.Create([<FromBody>] request: CreatePurchasingSessionRequest) : IActionResult =
        let mode =
            if isNull (box request) then None else request.mode

        let session = store.Create mode
        let location = ApiLinks.absolutePath this $"/{ApiRouteTemplates.PurchasingSessionCollection}/{session.id}"
        this.Response.Headers.Location <- location
        this.StatusCode(201, session) :> IActionResult

    [<HttpGet("{id}")>]
    member this.Get(id: string) : IActionResult =
        match store.TryGet id with
        | Some session -> this.Ok(session) :> IActionResult
        | None ->
            this.NotFound(errorPayload "SESSION_NOT_FOUND" $"Purchasing session '{id}' was not found." [||])
            :> IActionResult

    [<HttpPost("{id}/messages")>]
    member this.Message(id: string, [<FromBody>] request: PurchasingMessageRequest) : IActionResult =
        let text =
            if isNull (box request) then null else request.text

        match store.ApplyMessage(id, text) with
        | Ok session -> this.Ok(session) :> IActionResult
        | Error MessageRequired ->
            this.BadRequest(errorPayload "MESSAGE_REQUIRED" "A non-empty chat message is required." [||])
            :> IActionResult
        | Error(SessionNotFound missingId) ->
            this.NotFound(errorPayload "SESSION_NOT_FOUND" $"Purchasing session '{missingId}' was not found." [||])
            :> IActionResult
        | Error(PurchaseAlreadyIssued orderId) ->
            this.Conflict(errorPayload "ORDER_ALREADY_ISSUED" $"Order '{orderId}' has already been issued." [||])
            :> IActionResult
        | Error(PurchaseNotReady failures) ->
            this.Conflict(
                errorPayload
                    "PURCHASE_NOT_READY"
                    "The checked purchase-order capability cannot be constructed."
                    (failures |> List.toArray)
            )
            :> IActionResult

    [<HttpDelete("{id}")>]
    member this.Delete(id: string) : IActionResult =
        if store.Delete id then
            this.NoContent() :> IActionResult
        else
            this.NotFound(errorPayload "SESSION_NOT_FOUND" $"Purchasing session '{id}' was not found." [||])
            :> IActionResult
