# SESAR WebHook

API de webhook pour synchroniser les documents SESAR avec vos systèmes externes.

## Description

SESAR WebHook permet de recevoir automatiquement les documents synchronisés depuis votre voute SESAR et de les transférer vers vos systèmes d'affaires.

## Architecture

```
┌─────────────────┐    ┌─────────────────┐    ┌─────────────────┐
│   SESAR Vault   │───>│  WebHook API    │───>│  Votre Système  │
│   (Encrypted)   │    │  (Decryption)   │    │  (CRM, etc.)    │
└─────────────────┘    └─────────────────┘    └─────────────────┘
                              │
                    ┌─────────┴─────────┐
                    │   Core Library    │
                    │   - Auth Helpers  │
                    │   - Manifest Data │
                    └───────────────────┘
```

**Ce que SESAR gère :**
- Réception du webhook
- Déchiffrement du manifest
- Helpers d'authentification (OAuth2, API Key)
- Routage vers votre handler

**Ce que vous gérez :**
- Implémentez `WebhookHandlerBase`
- Utilisez nos auth helpers
- Faites vos propres appels HTTP
- Implémentez votre logique d'affaire

## Prérequis

- Windows Server 2016+ avec IIS
- .NET Framework 4.7.2
- SESAR installé et configuré
- Vos clés de chiffrement SESAR (WebHookEncryptionKey + IV)

## Installation rapide

### 1. Déployer l'API

```powershell
# Copier les fichiers vers IIS
Copy-Item -Path ".\SESARWebHook.API\*" -Destination "C:\inetpub\wwwroot\SESARWebHook" -Recurse

# Créer le site IIS (PowerShell en admin)
Import-Module WebAdministration
New-Website -Name "SESARWebHook" -Port 8080 -PhysicalPath "C:\inetpub\wwwroot\SESARWebHook" -ApplicationPool "DefaultAppPool"
```

### 2. Permissions IIS

L'identité du Application Pool doit avoir les droits **Lecture/Écriture** sur `connectors.secrets.json` car l'API chiffre le fichier au premier accès. Tous les autres fichiers doivent rester en **Lecture seule**.

```powershell
$appPoolName = "DefaultAppPool"
$sitePath = "C:\inetpub\wwwroot\SESARWebHook"
$secretsFile = Join-Path $sitePath "connectors.secrets.json"
$identity = "IIS AppPool\$appPoolName"

# Lecture seule sur le dossier du site
icacls $sitePath /grant "${identity}:(OI)(CI)R" /T

# Lecture/Écriture sur le fichier secrets (requis pour le chiffrement DPAPI automatique)
icacls $secretsFile /grant "${identity}:M"
```

> **Pourquoi Écriture sur le fichier secrets ?** Au premier accès, l'API lit le JSON en clair puis le ré-écrit immédiatement sous forme binaire chiffrée avec DPAPI. Une fois le fichier chiffré, vous pouvez optionnellement restreindre les droits à Lecture seule — l'API garde les secrets en cache mémoire et ne relit le fichier qu'au recyclage du AppPool.

### 3. Configurer les clés

Éditez `Web.config` et configurez :

```xml
<!-- Entropy de protection DPAPI (Base64) - recommandé pour sécurité additionnelle -->
<add key="FileEntropy" value="VOTRE_ENTROPY_BASE64" />

<!-- Scope DPAPI : CurrentUser (défaut) = seul le compte de service IIS peut déchiffrer -->
<!-- Mettre "LocalMachine" si plusieurs comptes doivent accéder aux secrets -->
<!-- <add key="DataProtectionScope" value="LocalMachine" /> -->
```

Puis configurez vos secrets dans `connectors.secrets.json` :

```json
{
  "WebHookEncryptionKey": "VOTRE_CLE_WEBHOOK_BASE64",
  "WebHookEncryptionIV": "VOTRE_IV_WEBHOOK_BASE64",
  "PrivateAESKey": "CLE_BASE64_FICHIERS_ICI_IV_BASE64_FICHIERS_ICI"
}
```

> **Note :** Au premier démarrage de l'API, le fichier JSON en clair est automatiquement
> chiffré avec Windows DPAPI. Seul le compte de service IIS pourra ensuite le déchiffrer.

### 4. Configurer SESAR

Dans votre configuration SESAR, définissez l'URL du webhook :

```
WebHook = https://votre-serveur/api/webhook/handler/mon-handler
```

### 5. Tester

```bash
curl https://votre-serveur/api/health
# {"Status":"Healthy","Timestamp":"2024-01-15T10:30:00Z"}
```

---

## Créer votre intégration personnalisée

### Étape 1 : Créer votre projet

```powershell
dotnet new classlib -n MonEntreprise.SESARHandler -f net472
cd MonEntreprise.SESARHandler
dotnet add package SESARWebHook.Core
```

### Étape 2 : Implémenter votre Handler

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

namespace MonEntreprise.SESARHandler
{
    public class MonDynamicsHandler : WebhookHandlerBase
    {
        private OAuth2ClientCredentialsHelper _auth;

        public override string HandlerId => "mon-dynamics";
        public override string DisplayName => "Mon Handler Dynamics 365";

        public override void Initialize(Dictionary<string, string> settings)
        {
            base.Initialize(settings);

            // Créer le helper d'auth avec la factory method
            _auth = OAuth2ClientCredentialsHelper.ForDynamics365(
                tenantId: GetRequiredSetting("TenantId"),
                clientId: GetRequiredSetting("ClientId"),
                clientSecret: GetRequiredSetting("ClientSecret"),
                dynamicsUrl: GetRequiredSetting("DynamicsUrl")
            );
        }

        public override async Task<IntegrationResult> ProcessAsync(
            StoreManifest manifest,
            WebhookContext context)
        {
            // 1. Extraire les données avec les helpers
            var email = GetSenderEmail(manifest);
            var subject = GetSubject(manifest);
            var fileCount = GetFileCount(manifest);

            // 2. Obtenir un token (auto-refresh géré par le helper)
            var token = await _auth.GetAccessTokenAsync();

            // 3. Faire votre appel API
            using (var client = new HttpClient())
            {
                client.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Bearer", token);
                client.DefaultRequestHeaders.Add("OData-MaxVersion", "4.0");
                client.DefaultRequestHeaders.Add("OData-Version", "4.0");

                var payload = new
                {
                    emailaddress1 = email,
                    subject = subject,
                    description = $"SESAR: {fileCount} fichiers - Request {context.RequestId}"
                };

                var json = JsonConvert.SerializeObject(payload);
                var content = new StringContent(json, Encoding.UTF8, "application/json");

                var dynamicsUrl = GetRequiredSetting("DynamicsUrl");
                var response = await client.PostAsync(
                    $"{dynamicsUrl}/api/data/v9.2/contacts",
                    content);

                if (response.IsSuccessStatusCode)
                {
                    return IntegrationResult.Ok("Contact créé dans Dynamics", HandlerId);
                }
                else
                {
                    var error = await response.Content.ReadAsStringAsync();
                    return IntegrationResult.Fail("Erreur API Dynamics", error, HandlerId);
                }
            }
        }
    }
}
```

### Étape 3 : Déployer

1. Compilez votre projet
2. Copiez la DLL dans `/Handlers/` :
   ```
   C:\inetpub\wwwroot\SESARWebHook\Handlers\MonEntreprise.SESARHandler.dll
   ```
3. Configurez dans `connectors.secrets.json` :
   ```json
   {
     "Handlers": {
       "mon-dynamics": {
         "Secrets": {
           "TenantId": "votre-tenant-id",
           "ClientId": "votre-client-id",
           "ClientSecret": "votre-secret",
           "DynamicsUrl": "https://yourorg.crm.dynamics.com"
         }
       }
     }
   }
   ```

---

## Auth Helpers disponibles

### OAuth2ClientCredentialsHelper

Pour Azure AD, SharePoint, Dynamics 365, et autres APIs Microsoft.

```csharp
// Dynamics 365
var auth = OAuth2ClientCredentialsHelper.ForDynamics365(
    tenantId, clientId, clientSecret, dynamicsUrl);

// SharePoint
var auth = OAuth2ClientCredentialsHelper.ForSharePoint(
    tenantId, clientId, clientSecret, sharePointUrl);

// Azure AD générique
var auth = OAuth2ClientCredentialsHelper.ForAzureAD(
    tenantId, clientId, clientSecret, scope);

// Obtenir le token
var token = await auth.GetAccessTokenAsync();
```

### OAuth2RefreshTokenHelper

Pour Zoho, Google, Salesforce, HubSpot, et autres APIs avec refresh token.

```csharp
// Zoho
var auth = OAuth2RefreshTokenHelper.ForZoho(
    clientId, clientSecret, refreshToken, accountsDomain);

// Google
var auth = OAuth2RefreshTokenHelper.ForGoogle(
    clientId, clientSecret, refreshToken);

// Salesforce
var auth = OAuth2RefreshTokenHelper.ForSalesforce(
    clientId, clientSecret, refreshToken, isSandbox: false);

// HubSpot
var auth = OAuth2RefreshTokenHelper.ForHubSpot(
    clientId, clientSecret, refreshToken);

// Obtenir le token
var token = await auth.GetAccessTokenAsync();
```

### ApiKeyHelper

Pour les APIs avec authentification par clé.

```csharp
// Dans un header personnalisé
var auth = ApiKeyHelper.InHeader("X-API-Key", apiKey);

// En Bearer token
var auth = ApiKeyHelper.AsBearer(apiKey);

// En Basic Auth
var auth = ApiKeyHelper.AsBasicAuth(username, apiKey);

// En Query String
var auth = ApiKeyHelper.InQueryString("api_key", apiKey);

// Appliquer à une requête
var request = new HttpRequestMessage(HttpMethod.Get, url);
auth.ApplyTo(request);

// Ou à un HttpClient
auth.ApplyTo(client);
```

---

## Helpers WebhookHandlerBase

```csharp
// Configuration
string GetSetting(string key);                    // Nullable
string GetRequiredSetting(string key);            // Throws if missing
string GetSetting(string key, string defaultVal); // Avec défaut
bool GetSettingBool(string key, bool defaultVal);
int GetSettingInt(string key, int defaultVal);

// Données du manifest
string GetSenderEmail(StoreManifest manifest);
string GetSubject(StoreManifest manifest);        // Décode Base64
int GetFileCount(StoreManifest manifest);
List<string> GetRecipientEmails(StoreManifest manifest);
bool IsReply(StoreManifest manifest);
string GetTrackingId(StoreManifest manifest);
string DecodeBase64(string base64);
```

---

## Exemple complet : Zoho CRM

```csharp
public class MonZohoHandler : WebhookHandlerBase
{
    private OAuth2RefreshTokenHelper _auth;
    private string _apiDomain;

    public override string HandlerId => "mon-zoho";
    public override string DisplayName => "Mon Handler Zoho";

    public override void Initialize(Dictionary<string, string> settings)
    {
        base.Initialize(settings);

        _auth = OAuth2RefreshTokenHelper.ForZoho(
            GetRequiredSetting("ClientId"),
            GetRequiredSetting("ClientSecret"),
            GetRequiredSetting("RefreshToken"),
            GetSetting("AccountsDomain", "https://accounts.zoho.com")
        );

        _apiDomain = GetSetting("Domain", "https://www.zohoapis.com");
    }

    public override async Task<IntegrationResult> ProcessAsync(
        StoreManifest manifest, WebhookContext context)
    {
        var token = await _auth.GetAccessTokenAsync();

        using (var client = new HttpClient())
        {
            // Zoho utilise "Zoho-oauthtoken" pas "Bearer"
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Zoho-oauthtoken", token);

            var record = new
            {
                data = new[] {
                    new {
                        Last_Name = GetSenderEmail(manifest),
                        Description = GetSubject(manifest)
                    }
                }
            };

            var response = await client.PostAsync(
                $"{_apiDomain}/crm/v3/Leads",
                new StringContent(
                    JsonConvert.SerializeObject(record),
                    Encoding.UTF8,
                    "application/json"));

            if (response.IsSuccessStatusCode)
                return IntegrationResult.Ok("Lead créé", HandlerId);

            var error = await response.Content.ReadAsStringAsync();
            return IntegrationResult.Fail("Erreur Zoho", error, HandlerId);
        }
    }
}
```

---

## Exemple : API Key simple

```csharp
public class MonApiHandler : WebhookHandlerBase
{
    private ApiKeyHelper _auth;

    public override string HandlerId => "mon-api";
    public override string DisplayName => "Mon API Handler";

    public override void Initialize(Dictionary<string, string> settings)
    {
        base.Initialize(settings);
        _auth = ApiKeyHelper.InHeader("X-API-Key", GetRequiredSetting("ApiKey"));
    }

    public override async Task<IntegrationResult> ProcessAsync(
        StoreManifest manifest, WebhookContext context)
    {
        using (var client = new HttpClient())
        {
            _auth.ApplyTo(client);

            var payload = new
            {
                sender = GetSenderEmail(manifest),
                subject = GetSubject(manifest),
                timestamp = context.ReceivedAt
            };

            var response = await client.PostAsync(
                GetRequiredSetting("TargetUrl"),
                new StringContent(
                    JsonConvert.SerializeObject(payload),
                    Encoding.UTF8,
                    "application/json"));

            return response.IsSuccessStatusCode
                ? IntegrationResult.Ok("Envoyé", HandlerId)
                : IntegrationResult.Fail("Erreur", await response.Content.ReadAsStringAsync(), HandlerId);
        }
    }
}
```

---

## Endpoints API

| Méthode | URL | Description |
|---------|-----|-------------|
| `POST` | `/api/webhook` | Webhook avec connecteur par défaut |
| `POST` | `/api/webhook/{connector-id}` | Webhook avec connecteur spécifique |
| `POST` | `/api/webhook/handler/{handler-id}` | Webhook avec handler personnalisé |
| `GET` | `/api/connectors` | Liste des connecteurs disponibles |
| `GET` | `/api/handlers` | Liste des handlers disponibles |
| `GET` | `/api/health` | Health check |

---

## Connecteurs built-in (exemples)

Les connecteurs built-in sont fournis comme exemples. Pour une intégration production, implémentez votre propre handler.

### FileSystem (debug/test)

```xml
<add key="Connector:filesystem:Enabled" value="true" />
<add key="Connector:filesystem:OutputPath" value="C:\SESARWebHook\Output\" />
```

### Zoho CRM, SharePoint, Dynamics

Voir `connectors.secrets.template.json` pour la configuration.

---

## Sécurité

| Type | Emplacement | Protection |
|------|-------------|------------|
| Paramètres non-sensibles | `Web.config` | Aucune |
| Tous les secrets (clés webhook, API keys, tokens) | `connectors.secrets.json` | Windows DPAPI (CurrentUser) |

### Chiffrement automatique

1. Copiez `connectors.secrets.template.json` vers `connectors.secrets.json`
2. Remplissez vos secrets en clair
3. Donnez les droits **Lecture/Écriture** sur ce fichier à l'identité du Application Pool IIS
4. Premier appel API : fichier chiffré automatiquement par DPAPI
5. Optionnel : après le chiffrement initial, vous pouvez restreindre le fichier à Lecture seule
6. Pour modifier les secrets : supprimez le fichier chiffré, déposez une nouvelle version en clair, et redonnez les droits d'écriture temporairement

---

## Mise à jour

**Votre handler (via NuGet) :**
```
Update-Package SESARWebHook.Core
```

**L'API (via GitHub Release) :**
- Téléchargez la nouvelle release
- Remplacez les fichiers (sauf `/Handlers/` et `connectors.secrets.json`)

---

## Support

- Documentation SESAR : https://help.secure-exchanges.com
- Support : support@secure-exchanges.com

## Licence

Copyright (c) Secure Exchanges Inc. Tous droits réservés.
