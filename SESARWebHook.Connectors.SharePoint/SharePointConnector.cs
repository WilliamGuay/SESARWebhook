using Newtonsoft.Json;
using SecureExchangesSDK.Models.Messenging;
using SESARWebHook.Core.Auth;
using SESARWebHook.Core.Interfaces;
using SESARWebHook.Core.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;

namespace SESARWebHook.Connectors.SharePoint
{
    /// <summary>
    /// Connector for SharePoint Online integration.
    /// Uploads files and creates list items from SESAR manifests.
    ///
    /// EXEMPLE DE CONFIGURATION (connectors.secrets.json):
    /// {
    ///   "sharepoint": {
    ///     "TenantId": "your-tenant-id",
    ///     "ClientId": "your-client-id",
    ///     "ClientSecret": "your-client-secret",
    ///     "SiteUrl": "https://yourtenant.sharepoint.com/sites/yoursite",
    ///     "DocumentLibrary": "Documents",
    ///     "ListName": "SESAR Exchanges"
    ///   }
    /// }
    /// </summary>
    public class SharePointConnector : IIntegrationConnector
    {
        private OAuth2ClientCredentialsHelper _authHelper;
        private string _siteUrl;
        private string _documentLibrary;
        private string _listName;

        public string ConnectorId => "sharepoint";
        public string DisplayName => "SharePoint Online";
        public string Description => "Uploads SESAR exchange documents to SharePoint Online document libraries";
        public string Version => "1.0.0";

        public IEnumerable<string> RequiredConfigurationKeys => new[]
        {
            "SiteUrl",
            "ClientId",
            "ClientSecret",
            "TenantId"
        };

        public void Initialize(Dictionary<string, string> settings)
        {
            _siteUrl = settings.ContainsKey("SiteUrl") ? settings["SiteUrl"] : "";
            _documentLibrary = settings.ContainsKey("DocumentLibrary") ? settings["DocumentLibrary"] : "Documents";
            _listName = settings.ContainsKey("ListName") ? settings["ListName"] : "";

            var tenantId = settings.ContainsKey("TenantId") ? settings["TenantId"] : "";
            var clientId = settings.ContainsKey("ClientId") ? settings["ClientId"] : "";
            var clientSecret = settings.ContainsKey("ClientSecret") ? settings["ClientSecret"] : "";

            if (!string.IsNullOrEmpty(tenantId) && !string.IsNullOrEmpty(clientId) && !string.IsNullOrEmpty(clientSecret))
            {
                // Utiliser le helper OAuth2 du Core
                _authHelper = OAuth2ClientCredentialsHelper.ForSharePoint(
                    tenantId,
                    clientId,
                    clientSecret,
                    _siteUrl
                );
            }
        }

        public async Task<bool> ValidateConfigurationAsync(Dictionary<string, string> settings)
        {
            foreach (var key in RequiredConfigurationKeys)
            {
                if (!settings.ContainsKey(key) || string.IsNullOrWhiteSpace(settings[key]))
                {
                    return false;
                }
            }

            return await Task.FromResult(true);
        }

        public async Task<bool> TestConnectionAsync()
        {
            if (_authHelper == null)
            {
                return false;
            }

            return await _authHelper.TestConnectionAsync();
        }

        public async Task<IntegrationResult> ProcessManifestAsync(StoreManifest manifest, WebhookContext context)
        {
            try
            {
                var accessToken = await _authHelper.GetAccessTokenAsync();

                using (var client = new HttpClient())
                {
                    client.DefaultRequestHeaders.Authorization =
                        new AuthenticationHeaderValue("Bearer", accessToken);
                    client.DefaultRequestHeaders.Accept.Add(
                        new MediaTypeWithQualityHeaderValue("application/json"));

                    // Create a JSON file with the manifest data
                    var fileName = $"SESAR_{context.RequestId}_{DateTime.Now:yyyyMMdd_HHmmss}.json";
                    var manifestJson = JsonConvert.SerializeObject(manifest, Formatting.Indented);
                    var fileContent = Encoding.UTF8.GetBytes(manifestJson);

                    // Upload to SharePoint document library
                    var uploadUrl = $"{_siteUrl}/_api/web/GetFolderByServerRelativeUrl('{_documentLibrary}')/Files/add(url='{fileName}',overwrite=true)";

                    var content = new ByteArrayContent(fileContent);
                    content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

                    var response = await client.PostAsync(uploadUrl, content);
                    var responseContent = await response.Content.ReadAsStringAsync();

                    if (!response.IsSuccessStatusCode)
                    {
                        return IntegrationResult.Fail(
                            $"SharePoint upload failed: {response.StatusCode}",
                            responseContent,
                            ConnectorId
                        );
                    }

                    var uploadResponse = JsonConvert.DeserializeObject<dynamic>(responseContent);
                    var fileUrl = uploadResponse?.ServerRelativeUrl?.ToString() ?? fileName;

                    // Optionally create a list item if configured
                    string listItemId = null;
                    if (!string.IsNullOrEmpty(_listName))
                    {
                        listItemId = await CreateListItemAsync(client, context, fileUrl);
                    }

                    return new IntegrationResult
                    {
                        Success = true,
                        Message = $"Document uploaded to SharePoint: {fileName}",
                        ConnectorId = ConnectorId,
                        ExternalReferenceId = fileUrl,
                        ItemsProcessed = 1,
                        Metadata = new Dictionary<string, object>
                        {
                            { "FileName", fileName },
                            { "FileUrl", fileUrl },
                            { "DocumentLibrary", _documentLibrary },
                            { "ListItemId", listItemId }
                        }
                    };
                }
            }
            catch (OAuth2Exception ex)
            {
                return IntegrationResult.Fail(
                    "SharePoint authentication failed",
                    ex.ToString(),
                    ConnectorId
                );
            }
            catch (Exception ex)
            {
                return IntegrationResult.Fail(
                    "Failed to upload to SharePoint",
                    ex.ToString(),
                    ConnectorId
                );
            }
        }

        private async Task<string> CreateListItemAsync(HttpClient client, WebhookContext context, string fileUrl)
        {
            try
            {
                var listItemUrl = $"{_siteUrl}/_api/web/lists/getbytitle('{_listName}')/items";

                var itemData = new
                {
                    Title = $"SESAR Exchange - {context.RequestId}",
                    SESAR_RequestId = context.RequestId,
                    SESAR_ReceivedAt = context.ReceivedAt.ToString("o"),
                    FileUrl = fileUrl
                };

                var json = JsonConvert.SerializeObject(itemData);
                var content = new StringContent(json, Encoding.UTF8, "application/json");

                var response = await client.PostAsync(listItemUrl, content);

                if (response.IsSuccessStatusCode)
                {
                    var responseContent = await response.Content.ReadAsStringAsync();
                    var listItem = JsonConvert.DeserializeObject<dynamic>(responseContent);
                    return listItem?.Id?.ToString();
                }

                return null;
            }
            catch
            {
                return null;
            }
        }
    }
}
