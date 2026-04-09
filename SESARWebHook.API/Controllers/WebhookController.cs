using Newtonsoft.Json;
using SecureExchangesSDK.Helpers;
using SecureExchangesSDK.Models.Messenging;
using SecureExchangesSDK.Models.Transport;
using SESARWebHook.Connectors.FileSystem;
using SESARWebHook.Core.Configuration;
using SESARWebHook.Core.Models;
using System.Collections.Generic;
using System.Configuration;
using System.Threading.Tasks;
using System.Web.Http;

namespace SESARWebHook.API.Controllers
{
  /// <summary>
  /// Wrapper class to match SESAR's JSON format: { "args": { ... } }
  /// </summary>
  public class SesarWebHookRequest
  {
    [JsonProperty("args")]
    public SesarWebHook Args { get; set; }
  }

  /// <summary>
  /// Main controller for receiving SESAR webhooks
  /// </summary>
  [RoutePrefix("api/webhook")]
  public class WebhookController : ApiController
  {
    /// <summary>
    /// Receives a webhook from SESAR and processes it with the default connector
    /// POST /api/webhook
    /// Format attendu: { "args": { "HashKey": "...", "CryptedObject": "..." } }
    /// </summary>
    [HttpPost]
    [Route("")]
    public async Task<IHttpActionResult> ProcessWebhook([FromBody] SesarWebHookRequest request)
    {
      if (request?.Args == null)
      {
        return BadRequest("Invalid webhook data. Expected format: { \"args\": { \"HashKey\": \"...\", \"CryptedObject\": \"...\" } }");
      }

      var defaultConnector = ConfigurationManager.AppSettings["DefaultConnectorId"] ?? "filesystem";
      return await ProcessWithConnector(request.Args, defaultConnector);
    }

    /// <summary>
    /// Receives a webhook from SESAR and processes it with a custom handler
    /// POST /api/webhook/handler/{handlerId}
    /// Format attendu: { "args": { "HashKey": "...", "CryptedObject": "..." } }
    ///
    /// This routes through the GenericConnector to the specified IWebhookHandler implementation.
    /// Handlers are loaded from DLLs in the /Handlers/ folder.
    /// </summary>
    [HttpPost]
    [Route("handler/{handlerId}")]
    public async Task<IHttpActionResult> ProcessWebhookWithHandler(
        string handlerId,
        [FromBody] SesarWebHookRequest request)
    {
      if (request?.Args == null)
      {
        return BadRequest("Invalid webhook data. Expected format: { \"args\": { \"HashKey\": \"...\", \"CryptedObject\": \"...\" } }");
      }

      if (string.IsNullOrEmpty(handlerId))
      {
        return BadRequest("Handler ID is required");
      }

      var processor = WebApiConfig.WebhookProcessor;
      if (processor == null)
      {
        return InternalServerError(new System.Exception("Webhook processor not initialized. Check encryption key configuration."));
      }

      // Verify handler exists
      var handlerRegistry = WebApiConfig.HandlerRegistry;
      if (handlerRegistry == null || !handlerRegistry.HandlerExists(handlerId))
      {
        return NotFound();
      }

      // Route through the GenericConnector with the handler ID in the context
      var genericConnector = WebApiConfig.GenericConnector;
      if (genericConnector == null)
      {
        return InternalServerError(new System.Exception("Generic connector not initialized."));
      }

      // Validate authentication and decrypt
      if (!processor.ValidateAuthentication(request.Args.HashKey))
      {
        return Content(System.Net.HttpStatusCode.Unauthorized, IntegrationResult.Fail(
            "Authentication failed", "Invalid hash key", handlerId));
      }

      string jsonPayload;
      try
      {
        jsonPayload = processor.DecryptPayload(request.Args.CryptedObject);
      }
      catch (System.Exception ex)
      {
        return Content(System.Net.HttpStatusCode.InternalServerError, IntegrationResult.Fail(
            "Decryption failed", ex.Message, handlerId));
      }

      SecureExchangesSDK.Models.Messenging.StoreManifest manifest;
      try
      {
        manifest = SecureExchangesSDK.Helpers.SerializationHelper.DeserializeFromJson<SecureExchangesSDK.Models.Messenging.StoreManifest>(jsonPayload);
      }
      catch (System.Exception ex)
      {
        return Content(System.Net.HttpStatusCode.InternalServerError, IntegrationResult.Fail(
            "Deserialization failed", ex.Message, handlerId));
      }

      // Create context with handler ID
      var context = new WebhookContext
      {
        ConnectorId = handlerId,
        Metadata = new Dictionary<string, object>
                {
                    { "HandlerId", handlerId }
                },
        RawPayload = jsonPayload
      };

      // Process through the generic connector
      var result = await genericConnector.ProcessManifestAsync(manifest, context);

      if (result.Success)
      {
        return Ok(result);
      }
      else
      {
        return Content(System.Net.HttpStatusCode.InternalServerError, result);
      }
    }

    /// <summary>
    /// Receives a webhook from SESAR and processes it with a specific connector
    /// POST /api/webhook/{connectorId}
    /// Format attendu: { "args": { "HashKey": "...", "CryptedObject": "..." } }
    /// </summary>
    [HttpPost]
    [Route("{connectorId}")]
    public async Task<IHttpActionResult> ProcessWebhookWithConnector(
        string connectorId,
        [FromBody] SesarWebHookRequest request)
    {
      if (request?.Args == null)
      {
        return BadRequest("Invalid webhook data. Expected format: { \"args\": { \"HashKey\": \"...\", \"CryptedObject\": \"...\" } }");
      }

      if (string.IsNullOrEmpty(connectorId))
      {
        return BadRequest("Connector ID is required");
      }

      return await ProcessWithConnector(request.Args, connectorId);
    }

    /// <summary>
    /// Receives a webhook and processes it with multiple connectors
    /// POST /api/webhook/multi?connectors=zoho-crm,sharepoint
    /// Format attendu: { "args": { "HashKey": "...", "CryptedObject": "..." } }
    /// </summary>
    [HttpPost]
    [Route("multi")]
    public async Task<IHttpActionResult> ProcessWebhookMultiple(
        [FromUri] string connectors,
        [FromBody] SesarWebHookRequest request)
    {
      if (request?.Args == null)
      {
        return BadRequest("Invalid webhook data. Expected format: { \"args\": { \"HashKey\": \"...\", \"CryptedObject\": \"...\" } }");
      }

      if (string.IsNullOrEmpty(connectors))
      {
        return BadRequest("At least one connector ID is required");
      }

      var processor = WebApiConfig.WebhookProcessor;
      if (processor == null)
      {
        return InternalServerError(new System.Exception("Webhook processor not initialized. Check encryption key configuration."));
      }

      var connectorIds = connectors.Split(',');
      var results = await processor.ProcessWebhookWithMultipleConnectorsAsync(request.Args, connectorIds);

      return Ok(new
      {
        Success = true,
        Results = results
      });
    }

    /// <summary>
    /// Receives a webhook and processes it with multiple custom handlers
    /// POST /api/webhook/handler/multi?handlers=my-crm,my-erp
    /// Format attendu: { "args": { "HashKey": "...", "CryptedObject": "..." } }
    ///
    /// Useful for triggering multiple actions from a single SESAR event,
    /// for example: create a CRM contact AND file a support ticket AND archive to SharePoint.
    /// </summary>
    [HttpPost]
    [Route("handler/multi")]
    public async Task<IHttpActionResult> ProcessWebhookWithMultipleHandlers(
        [FromUri] string handlers,
        [FromBody] SesarWebHookRequest request)
    {
      if (request?.Args == null)
      {
        return BadRequest("Invalid webhook data. Expected format: { \"args\": { \"HashKey\": \"...\", \"CryptedObject\": \"...\" } }");
      }

      if (string.IsNullOrEmpty(handlers))
      {
        return BadRequest("At least one handler ID is required. Usage: /api/webhook/handler/multi?handlers=handler1,handler2");
      }

      var processor = WebApiConfig.WebhookProcessor;
      if (processor == null)
      {
        return InternalServerError(new System.Exception("Webhook processor not initialized. Check encryption key configuration."));
      }

      var handlerRegistry = WebApiConfig.HandlerRegistry;
      var genericConnector = WebApiConfig.GenericConnector;
      if (handlerRegistry == null || genericConnector == null)
      {
        return InternalServerError(new System.Exception("Handler system not initialized."));
      }

      // Validate authentication
      if (!processor.ValidateAuthentication(request.Args.HashKey))
      {
        return Content(System.Net.HttpStatusCode.Unauthorized, IntegrationResult.Fail(
            "Authentication failed", "Invalid hash key", "multi-handler"));
      }

      // Decrypt once, reuse for all handlers
      string jsonPayload;
      try
      {
        jsonPayload = processor.DecryptPayload(request.Args.CryptedObject);
      }
      catch (System.Exception ex)
      {
        return Content(System.Net.HttpStatusCode.InternalServerError, IntegrationResult.Fail(
            "Decryption failed", ex.Message, "multi-handler"));
      }

      SecureExchangesSDK.Models.Messenging.StoreManifest manifest;
      try
      {
        manifest = SecureExchangesSDK.Helpers.SerializationHelper.DeserializeFromJson<SecureExchangesSDK.Models.Messenging.StoreManifest>(jsonPayload);
      }
      catch (System.Exception ex)
      {
        return Content(System.Net.HttpStatusCode.InternalServerError, IntegrationResult.Fail(
            "Deserialization failed", ex.Message, "multi-handler"));
      }

      // Process each handler in parallel
      var handlerIds = handlers.Split(',');
      var tasks = new List<Task<IntegrationResult>>();
      var unknownHandlers = new List<string>();

      foreach (var handlerId in handlerIds)
      {
        var id = handlerId.Trim();
        if (string.IsNullOrEmpty(id)) continue;

        if (!handlerRegistry.HandlerExists(id))
        {
          unknownHandlers.Add(id);
          continue;
        }

        var context = new WebhookContext
        {
          ConnectorId = id,
          Metadata = new Dictionary<string, object>
                    {
                        { "HandlerId", id }
                    },
          RawPayload = jsonPayload
        };

        tasks.Add(genericConnector.ProcessManifestAsync(manifest, context));
      }

      var results = new List<object>();

      // Add errors for unknown handlers
      foreach (var unknown in unknownHandlers)
      {
        results.Add(IntegrationResult.Fail("Handler not found", $"No handler registered with ID '{unknown}'", unknown));
      }

      // Wait for all handler tasks to complete
      if (tasks.Count > 0)
      {
        var handlerResults = await Task.WhenAll(tasks);
        foreach (var result in handlerResults)
        {
          results.Add(result);
        }
      }

      return Ok(new
      {
        Success = unknownHandlers.Count == 0 && tasks.Count > 0,
        TotalHandlers = handlerIds.Length,
        Processed = tasks.Count,
        Failed = unknownHandlers.Count,
        Results = results
      });
    }

    private async Task<IHttpActionResult> ProcessWithConnector(SesarWebHook webhookData, string connectorId)
    {
      var processor = WebApiConfig.WebhookProcessor;
      if (processor == null)
      {
        return InternalServerError(new System.Exception("Webhook processor not initialized. Check encryption key configuration."));
      }

      // Load connector settings and initialize if needed
      var settings = WebApiConfig.GetConnectorSettings(connectorId);
      var connector = WebApiConfig.ConnectorRegistry.GetOrCreateConnector(connectorId, settings);

      if (connector == null)
      {
        return NotFound();
      }



      var result = await processor.ProcessWebhookAsync(webhookData, connectorId);

      if (result.Success)
      {
        return Ok(result);
      }
      else
      {
        return Content(System.Net.HttpStatusCode.InternalServerError, result);
      }
    }
  }
}
