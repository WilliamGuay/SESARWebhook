# SESAR WebHook Integration Framework

Generic webhook integration framework for [Secure Exchanges (SESAR)](https://www.secure-exchanges.com). Receive encrypted documents from your SESAR vault and route them to any business system: CRM, ERP, SharePoint, file storage, or any custom API.

## How It Works

```
┌───────────────────┐     ┌────────────────────────┐     ┌───────────────────┐
│   SESAR Vault     │────>│    WebHook API         │────>│  Your System      │
│   (Encrypted)     │     │   - Decrypt            │     │  - CRM            │
│                   │     │   - Authenticate       │     │  - SharePoint     │
└───────────────────┘     │   - Route              │     │  - Dynamics 365   │
                          └──────────┬─────────────┘     │  - Custom API     │
                                     │                   └───────────────────┘
                          ┌──────────┴──────────────┐
                          │   Core Library          │
                          │   - OAuth2 Helpers      │
                          │   - API Key Auth        │
                          │   - Data Protection     │
                          │   - Manifest Parsing    │
                          └─────────────────────────┘
```

**What the framework handles:** webhook reception, payload decryption, authentication helpers (OAuth2, API Key, Basic Auth), handler routing, and secrets encryption via Windows DPAPI.

**What you implement:** your business logic in a simple handler class. Extract the data you need from the manifest, call your API, done.

## Quick Start

### Prerequisites

- Windows Server 2016+ with IIS
- .NET Framework 4.7.2
- SESAR installed and configured
- Your SESAR webhook encryption keys (Key + IV) and optional PrivateAESKey

### 1. Clone and Build

```powershell
git clone https://github.com/your-org/SESARWebHook.git
cd SESARWebHook
nuget restore SESARWebHook.sln
msbuild SESARWebHook.sln /p:Configuration=Release
```

### 2. Deploy to IIS

```powershell
# Copy build output to IIS
Copy-Item -Path ".\SESARWebHook.API\bin\*" -Destination "C:\inetpub\wwwroot\SESARWebHook" -Recurse

# Create IIS site (PowerShell as admin)
Import-Module WebAdministration
New-Website -Name "SESARWebHook" -Port 8080 -PhysicalPath "C:\inetpub\wwwroot\SESARWebHook" -ApplicationPool "DefaultAppPool"
```

### 3. Configure IIS Permissions

The Application Pool identity needs **Read/Write** access to `connectors.secrets.json` because the API encrypts the file on first read. All other files should remain **Read-only**.

```powershell
# Grant Read/Write on the secrets file to the AppPool identity
$appPoolName = "DefaultAppPool"
$sitePath = "C:\inetpub\wwwroot\SESARWebHook"
$secretsFile = Join-Path $sitePath "connectors.secrets.json"

# AppPool identity = IIS AppPool\<PoolName>
$identity = "IIS AppPool\$appPoolName"

# Read-only on the site folder (default)
icacls $sitePath /grant "${identity}:(OI)(CI)R" /T

# Read/Write on the secrets file (required for DPAPI auto-encryption)
icacls $secretsFile /grant "${identity}:M"

# Read/Write on the logs folder if logging is enabled
$logsPath = "C:\SESARWebHook\Logs"
if (!(Test-Path $logsPath)) { New-Item -ItemType Directory -Path $logsPath -Force }
icacls $logsPath /grant "${identity}:(OI)(CI)M"
```

> **Why Read/Write on secrets?** On first access, the API reads the plaintext JSON and immediately re-writes it as DPAPI-encrypted binary. After encryption, you can optionally restrict the file back to Read-only — the API caches secrets in memory and only needs to re-read the file on AppPool recycle.

### 4. Configure DPAPI Protection

Edit `Web.config`:

```xml
<!-- DPAPI entropy (Base64) - recommended for additional security -->
<add key="FileEntropy" value="YOUR_BASE64_ENTROPY" />

<!-- Optional: allow all processes on the machine to decrypt (less secure) -->
<!-- <add key="DataProtectionScope" value="LocalMachine" /> -->
```

### 5. Configure Secrets

Copy `connectors.secrets.template.json` to `connectors.secrets.json` and fill in your credentials:

```json
{
  "WebHookEncryptionKey": "your-webhook-key-base64",
  "WebHookEncryptionIV": "your-webhook-iv-base64",
  "PrivateAESKey": "base64Key_base64IV",
  "Connectors": {
    "zoho-crm": {
      "Secrets": {
        "ClientId": "your-client-id",
        "ClientSecret": "your-client-secret",
        "RefreshToken": "your-refresh-token"
      }
    }
  }
}
```

> **Automatic encryption:** On first API call, the secrets file is automatically encrypted with Windows DPAPI (`ProtectedData.Protect`). The plaintext file is replaced by an encrypted binary. By default (`CurrentUser` scope), only the IIS AppPool identity can decrypt it. To update secrets, delete the encrypted file and provide a new plaintext version.

### 6. Configure SESAR

In your SESAR configuration, set the webhook URL:

```
WebHook = https://your-server/api/webhook/filesystem
```

### 7. Test

```bash
curl https://your-server/api/health
# {"Status":"Healthy","Timestamp":"2026-02-17T10:30:00Z"}

curl https://your-server/api/connectors
# Lists all available connectors

curl https://your-server/api/handlers
# Lists all loaded custom handlers
```

## Architecture

### Two Ways to Integrate

**Option A: Built-in Connectors** (ready to use, configure and go)

| Connector | ID | Description |
|-----------|-----|-------------|
| FileSystem | `filesystem` | Writes manifests to disk (debug/test) |
| Zoho CRM | `zoho-crm` | Creates records in Zoho CRM |
| SharePoint | `sharepoint` | Uploads documents to SharePoint Online |
| Dynamics 365 | `dynamics` | Creates entities in Dynamics 365 |

**Option B: Custom Handlers** (implement your own logic)

Create a class that extends `WebhookHandlerBase`, compile it as a DLL, and drop it in the `/Handlers/` folder. The framework loads it automatically.

### Project Structure

```
SESARWebHook/
├── SESARWebHook.sln                          # Solution file
├── SESARWebHook.API/                         # REST API (entry point)
│   ├── Controllers/
│   │   ├── WebhookController.cs              # Receives webhooks
│   │   ├── ConnectorsController.cs           # Lists/tests connectors
│   │   ├── HandlersController.cs             # Lists/tests handlers
│   │   └── HealthController.cs               # Health check
│   ├── Web.config                            # Non-sensitive configuration
│   └── connectors.secrets.template.json      # Secrets template
├── SESARWebHook.Core/                        # Core library
│   ├── Auth/                                 # Authentication helpers
│   │   ├── OAuth2ClientCredentialsHelper.cs  # Azure AD, SharePoint, Dynamics
│   │   ├── OAuth2RefreshTokenHelper.cs       # Zoho, Google, Salesforce, HubSpot
│   │   └── ApiKeyHelper.cs                   # API Key, Bearer, Basic Auth
│   ├── Configuration/                        # Config & secrets management
│   │   ├── SecureConfigManager.cs            # DPAPI encryption for secrets
│   │   └── WebHookConfigHelper.cs            # Keys & settings loading
│   ├── Connectors/
│   │   └── GenericConnector.cs               # Routes to custom handlers
│   ├── Interfaces/                           # Extension points
│   │   ├── IIntegrationConnector.cs          # Built-in connector interface
│   │   └── IWebhookHandler.cs               # Custom handler interface
│   ├── Services/
│   │   ├── ConnectorRegistry.cs              # Connector management
│   │   ├── HandlerRegistry.cs                # Dynamic DLL loading
│   │   └── WebhookProcessor.cs               # Decrypt & route webhooks
│   └── WebhookHandlerBase.cs                 # Base class with helpers
├── SESARWebHook.Connectors.FileSystem/       # Example: File system
├── SESARWebHook.Connectors.ZohoCRM/          # Example: Zoho CRM
├── SESARWebHook.Connectors.SharePoint/       # Example: SharePoint Online
├── SESARWebHook.Connectors.Dynamics/         # Example: Dynamics 365
├── SESARWebHook.Connectors.Template/         # Starter template
├── SESARWebHook.Tests/                       # Unit tests (MSTest)
└── Legacy/                                   # Legacy ASMX reference
```

## Create Your Own Handler

### Step 1: Create a Class Library

```powershell
# In Visual Studio, create a new Class Library (.NET Framework 4.7.2)
# Add reference to SESARWebHook.Core
```

### Step 2: Implement Your Handler

```csharp
using SecureExchangesSDK.Models.Messenging;
using SESARWebHook.Core;
using SESARWebHook.Core.Auth;
using SESARWebHook.Core.Models;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;

public class MyCrmHandler : WebhookHandlerBase
{
    private OAuth2ClientCredentialsHelper _auth;

    public override string HandlerId => "my-crm";
    public override string DisplayName => "My CRM Handler";

    public override void Initialize(Dictionary<string, string> settings)
    {
        base.Initialize(settings);

        _auth = OAuth2ClientCredentialsHelper.ForDynamics365(
            tenantId: GetRequiredSetting("TenantId"),
            clientId: GetRequiredSetting("ClientId"),
            clientSecret: GetRequiredSetting("ClientSecret"),
            dynamicsUrl: GetRequiredSetting("CrmUrl")
        );
    }

    public override async Task<IntegrationResult> ProcessAsync(
        StoreManifest manifest, WebhookContext context)
    {
        // Extract data using built-in helpers
        var email = GetSenderEmail(manifest);
        var subject = GetSubject(manifest);
        var fileCount = GetFileCount(manifest);

        // Get OAuth2 token (cached + auto-refresh)
        var token = await _auth.GetAccessTokenAsync();

        // Call your API
        using (var client = new HttpClient())
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", token);

            var payload = new {
                emailaddress1 = email,
                subject = subject,
                description = $"SESAR: {fileCount} files"
            };

            var response = await client.PostAsync(
                $"{GetRequiredSetting("CrmUrl")}/api/data/v9.2/contacts",
                new StringContent(
                    JsonConvert.SerializeObject(payload),
                    Encoding.UTF8, "application/json"));

            return response.IsSuccessStatusCode
                ? IntegrationResult.Ok("Contact created", HandlerId)
                : IntegrationResult.Fail("API error",
                    await response.Content.ReadAsStringAsync(), HandlerId);
        }
    }
}
```

### Step 3: Deploy

1. Build your project
2. Copy the DLL to `/Handlers/`:
   ```
   C:\inetpub\wwwroot\SESARWebHook\Handlers\MyCompany.SESARHandler.dll
   ```
3. Add secrets to `connectors.secrets.json`:
   ```json
   {
     "Handlers": {
       "my-crm": {
         "Secrets": {
           "TenantId": "...",
           "ClientId": "...",
           "ClientSecret": "...",
           "CrmUrl": "https://yourorg.crm.dynamics.com"
         }
       }
     }
   }
   ```
4. Configure SESAR webhook URL:
   ```
   https://your-server/api/webhook/handler/my-crm
   ```

## Authentication Helpers

### OAuth2 Client Credentials (Azure AD, SharePoint, Dynamics)

```csharp
// Dynamics 365
var auth = OAuth2ClientCredentialsHelper.ForDynamics365(tenantId, clientId, clientSecret, dynamicsUrl);

// SharePoint Online
var auth = OAuth2ClientCredentialsHelper.ForSharePoint(tenantId, clientId, clientSecret, sharePointUrl);

// Generic Azure AD
var auth = OAuth2ClientCredentialsHelper.ForAzureAD(tenantId, clientId, clientSecret, scope);

var token = await auth.GetAccessTokenAsync(); // Cached + auto-refresh
```

### OAuth2 Refresh Token (Zoho, Google, Salesforce, HubSpot)

```csharp
var auth = OAuth2RefreshTokenHelper.ForZoho(clientId, clientSecret, refreshToken);
var auth = OAuth2RefreshTokenHelper.ForGoogle(clientId, clientSecret, refreshToken);
var auth = OAuth2RefreshTokenHelper.ForSalesforce(clientId, clientSecret, refreshToken);
var auth = OAuth2RefreshTokenHelper.ForHubSpot(clientId, clientSecret, refreshToken);

var token = await auth.GetAccessTokenAsync();
```

### API Key (Header, Bearer, Basic Auth, Query String)

```csharp
var auth = ApiKeyHelper.InHeader("X-API-Key", apiKey);
var auth = ApiKeyHelper.AsBearer(apiKey);
var auth = ApiKeyHelper.AsBasicAuth(username, apiKey);
var auth = ApiKeyHelper.InQueryString("api_key", apiKey);

auth.ApplyTo(httpRequest); // or auth.ApplyTo(httpClient);
```

## WebhookHandlerBase Helpers

```csharp
// Configuration
string GetSetting(string key);                    // Returns null if not found
string GetRequiredSetting(string key);             // Throws if missing
string GetSetting(string key, string defaultVal);  // With default
bool GetSettingBool(string key, bool defaultVal);
int GetSettingInt(string key, int defaultVal);

// Manifest data extraction
string GetSenderEmail(StoreManifest manifest);
string GetSubject(StoreManifest manifest);         // Auto-decodes Base64
int GetFileCount(StoreManifest manifest);
List<string> GetRecipientEmails(StoreManifest manifest);
bool IsReply(StoreManifest manifest);
string GetTrackingId(StoreManifest manifest);
string DecodeBase64(string base64);
```

## API Endpoints

| Method | URL | Description |
|--------|-----|-------------|
| `POST` | `/api/webhook` | Process with default connector |
| `POST` | `/api/webhook/{connectorId}` | Process with specific built-in connector |
| `POST` | `/api/webhook/handler/{handlerId}` | Process with custom handler |
| `POST` | `/api/webhook/multi?connectors=id1,id2` | Process with multiple connectors |
| `POST` | `/api/webhook/handler/multi?handlers=id1,id2` | Process with multiple custom handlers |
| `GET` | `/api/connectors` | List available connectors |
| `GET` | `/api/connectors/{id}` | Get connector details |
| `POST` | `/api/connectors/{id}/test` | Test connector connection |
| `GET` | `/api/handlers` | List loaded custom handlers |
| `GET` | `/api/handlers/{id}` | Get handler details |
| `POST` | `/api/handlers/{id}/test` | Test handler connection |
| `POST` | `/api/handlers/rescan` | Rescan handlers folder for new DLLs |
| `GET` | `/api/health` | Health check |
| `GET` | `/api/health/status` | Detailed status with connector list |

## Security

| Data Type | Location | Protection |
|-----------|----------|------------|
| Non-sensitive settings | `Web.config` | None (standard IIS) |
| All secrets (webhook keys, API keys, tokens) | `connectors.secrets.json` | Windows DPAPI (auto-encrypted) |

**How DPAPI protection works:**

1. You deploy `connectors.secrets.json` as plaintext JSON (starts with `{`)
2. On first access, the API reads the JSON, then immediately encrypts the file with `ProtectedData.Protect(data, entropy, scope)`
3. All subsequent reads detect the encrypted binary, decrypt it with `ProtectedData.Unprotect`, and cache the result in memory
4. The `FileEntropy` (from `Web.config`) adds an additional layer of protection
5. By default (`DataProtectionScope.CurrentUser`), only the IIS AppPool identity can decrypt — copying the file to another machine or user is useless

## Configuration Reference

### Web.config Settings

```xml
<!-- DPAPI entropy for secrets protection (Base64) -->
<add key="FileEntropy" value="BASE64_ENTROPY" />

<!-- Optional: "CurrentUser" (default) or "LocalMachine" for shared access -->
<!-- <add key="DataProtectionScope" value="LocalMachine" /> -->

<!-- Default connector when no ID is specified -->
<add key="DefaultConnectorId" value="filesystem" />

<!-- Optional: custom path for secrets file (default: app directory) -->
<!-- <add key="ConnectorsSecretsPath" value="C:\Config\connectors.secrets.json" /> -->

<!-- Custom handlers folder -->
<add key="HandlersPath" value="~\Handlers\" />

<!-- Enable/disable connectors -->
<add key="Connector:filesystem:Enabled" value="true" />
<add key="Connector:filesystem:OutputPath" value="C:\SESARWebHook\Output\" />
<add key="Connector:zoho-crm:Enabled" value="false" />
<add key="Connector:sharepoint:Enabled" value="false" />
<add key="Connector:dynamics:Enabled" value="false" />

<!-- Enable/disable handlers -->
<add key="Handler:my-crm:Enabled" value="true" />

<!-- Logging -->
<add key="EnableDetailedLogging" value="false" />
```

## Updating

**Your handler (via NuGet):**
```
Update-Package SESARWebHook.Core
```

**The API (via GitHub Release):**
- Download the new release
- Replace files (keep `/Handlers/` and `connectors.secrets.json`)

## Support

- SESAR Documentation: https://help.secure-exchanges.com
- Support: support@secure-exchanges.com

## License

Copyright (c) Secure Exchanges Inc. All rights reserved.
