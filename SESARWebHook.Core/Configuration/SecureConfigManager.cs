using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SESARWebHook.Core.Configuration
{
    /// <summary>
    /// Gestionnaire de configuration sécurisée pour les secrets des connecteurs et handlers.
    /// Utilise Windows DPAPI (ProtectedData) pour chiffrer le fichier JSON au premier accès.
    ///
    /// FONCTIONNEMENT :
    /// 1. Le client dépose un fichier connectors.secrets.json en clair (JSON)
    /// 2. Au premier appel, le fichier est lu, désérialisé, puis immédiatement chiffré avec DPAPI
    /// 3. Les appels suivants lisent le fichier chiffré, le déchiffrent en mémoire (avec cache)
    ///
    /// SÉCURITÉ :
    /// - ProtectedData.Protect avec DataProtectionScope configurable (CurrentUser par défaut, ou LocalMachine)
    /// - FileEntropy optionnel dans Web.config pour ajouter une entropie supplémentaire
    /// - Seul le compte de service IIS (même machine / même user) peut déchiffrer les données
    ///
    /// Pour modifier les secrets :
    /// 1. Supprimer le fichier connectors.secrets.json chiffré
    /// 2. Déposer une nouvelle version en clair (JSON valide commençant par '{')
    /// 3. L'API le chiffrera automatiquement au prochain accès
    /// </summary>
    public static class SecureConfigManager
    {
        private const string SecretsFileName = "connectors.secrets.json";
        private static ConnectorsSecretsConfig _cachedSecrets;
        private static readonly object _lock = new object();

        /// <summary>
        /// Chemin vers le fichier de secrets.
        /// Par défaut : même répertoire que l'application.
        /// Configurable via Web.config avec "ConnectorsSecretsPath".
        /// </summary>
        public static string SecretsFilePath
        {
            get
            {
                var customPath = ConfigurationManager.AppSettings["ConnectorsSecretsPath"];
                if (!string.IsNullOrEmpty(customPath))
                {
                    return customPath;
                }

                var appPath = AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(appPath, SecretsFileName);
            }
        }

        /// <summary>
        /// Scope de protection DPAPI.
        /// Par défaut : CurrentUser (seul le compte de service IIS peut déchiffrer).
        /// Configurable via Web.config "DataProtectionScope" = "LocalMachine" si plusieurs
        /// comptes sur la même machine doivent accéder aux secrets.
        /// </summary>
        public static DataProtectionScope ProtectionScope
        {
            get
            {
                var scope = ConfigurationManager.AppSettings["DataProtectionScope"];
                if (!string.IsNullOrEmpty(scope) &&
                    scope.Equals("LocalMachine", StringComparison.OrdinalIgnoreCase))
                {
                    return DataProtectionScope.LocalMachine;
                }
                return DataProtectionScope.CurrentUser;
            }
        }

        /// <summary>
        /// Entropie optionnelle pour DPAPI (Base64 dans Web.config "FileEntropy")
        /// </summary>
        private static byte[] GetEntropy()
        {
            var entropy = ConfigurationManager.AppSettings["FileEntropy"];
            if (!string.IsNullOrEmpty(entropy))
            {
                try
                {
                    return Convert.FromBase64String(entropy);
                }
                catch
                {
                    // Si l'entropie est invalide, on continue sans
                }
            }
            return null;
        }

        #region Lecture / Écriture protégée

        /// <summary>
        /// Configuration des secrets (chargée, déchiffrée et mise en cache).
        /// Au premier accès avec un fichier JSON en clair, le fichier est chiffré automatiquement.
        /// </summary>
        public static ConnectorsSecretsConfig Secrets
        {
            get
            {
                if (_cachedSecrets != null)
                    return _cachedSecrets;

                lock (_lock)
                {
                    // Double-check après le lock
                    if (_cachedSecrets != null)
                        return _cachedSecrets;

                    _cachedSecrets = LoadAndProtectSecrets();
                    return _cachedSecrets;
                }
            }
        }

        /// <summary>
        /// Charge le fichier de secrets. Si le fichier est en clair (JSON), il est chiffré immédiatement.
        /// Si déjà chiffré (DPAPI), il est déchiffré en mémoire.
        /// </summary>
        private static ConnectorsSecretsConfig LoadAndProtectSecrets()
        {
            string filePath = SecretsFilePath;

            if (!File.Exists(filePath))
            {
                System.Diagnostics.Trace.TraceWarning(
                    $"[SecureConfigManager] Fichier de secrets introuvable : '{filePath}'");
                return new ConnectorsSecretsConfig();
            }

            byte[] entropy = GetEntropy();
            byte[] fileBytes = File.ReadAllBytes(filePath);

            if (IsPlainTextJson(fileBytes))
            {
                // Fichier en CLAIR — le lire, le désérialiser, puis le chiffrer immédiatement
                string fileContent = Encoding.UTF8.GetString(fileBytes);
                var config = JsonConvert.DeserializeObject<ConnectorsSecretsConfig>(fileContent);

                // Chiffrer et réécrire le fichier
                ProtectAndSave(filePath, fileContent, entropy);

                return config ?? new ConnectorsSecretsConfig();
            }
            else
            {
                // Fichier CHIFFRÉ — le déchiffrer avec DPAPI
                try
                {
                    byte[] decryptedBytes = ProtectedData.Unprotect(fileBytes, entropy, ProtectionScope);
                    string json = Encoding.UTF8.GetString(decryptedBytes);
                    var config = JsonConvert.DeserializeObject<ConnectorsSecretsConfig>(json);
                    return config ?? new ConnectorsSecretsConfig();
                }
                catch (CryptographicException ex)
                {
                    throw new ConfigurationErrorsException(
                        $"Impossible de déchiffrer le fichier de secrets '{filePath}'. " +
                        $"Scope={ProtectionScope}, User={Environment.UserName}, Machine={Environment.MachineName}. " +
                        "Vérifiez que le fichier a été chiffré par le même compte de service et sur la même machine. " +
                        "Pour réinitialiser : supprimez le fichier chiffré et déposez une nouvelle version en clair.",
                        ex);
                }
            }
        }

        /// <summary>
        /// Détecte si le fichier est du JSON en clair (vs binaire chiffré DPAPI).
        /// Gère le BOM UTF-8 (EF BB BF) que Notepad/Visual Studio ajoutent souvent.
        /// </summary>
        private static bool IsPlainTextJson(byte[] fileBytes)
        {
            if (fileBytes == null || fileBytes.Length == 0)
                return false;

            int offset = 0;

            // Sauter le BOM UTF-8 (0xEF 0xBB 0xBF) si présent
            if (fileBytes.Length >= 3 &&
                fileBytes[0] == 0xEF &&
                fileBytes[1] == 0xBB &&
                fileBytes[2] == 0xBF)
            {
                offset = 3;
            }

            // Sauter les espaces/tabs/retours à la ligne
            while (offset < fileBytes.Length)
            {
                byte b = fileBytes[offset];
                if (b == ' ' || b == '\t' || b == '\r' || b == '\n')
                {
                    offset++;
                    continue;
                }
                break;
            }

            // JSON valide commence par '{'
            return offset < fileBytes.Length && fileBytes[offset] == (byte)'{';
        }

        /// <summary>
        /// Chiffre le contenu JSON avec DPAPI et le sauvegarde sur le disque.
        /// </summary>
        private static void ProtectAndSave(string filePath, string jsonContent, byte[] entropy)
        {
            try
            {
                byte[] dataBytes = Encoding.UTF8.GetBytes(jsonContent);
                byte[] protectedBytes = ProtectedData.Protect(dataBytes, entropy, ProtectionScope);
                File.WriteAllBytes(filePath, protectedBytes);

                System.Diagnostics.Trace.TraceInformation(
                    $"[SecureConfigManager] Fichier de secrets chiffré avec succès ({protectedBytes.Length} octets, Scope={ProtectionScope})");
            }
            catch (CryptographicException ex)
            {
                System.Diagnostics.Trace.TraceError(
                    $"[SecureConfigManager] ERREUR DPAPI Protect : {ex.Message} | Scope={ProtectionScope} | User={Environment.UserName}");
            }
            catch (UnauthorizedAccessException ex)
            {
                System.Diagnostics.Trace.TraceError(
                    $"[SecureConfigManager] ERREUR PERMISSION ÉCRITURE sur '{filePath}' : {ex.Message} | " +
                    $"User={Environment.UserName} — Le compte Application Pool IIS doit avoir les droits Lecture/Écriture sur ce fichier.");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    $"[SecureConfigManager] ERREUR inattendue lors du chiffrement : {ex.GetType().Name}: {ex.Message}");
            }
        }

        #endregion

        #region Accès aux secrets

        /// <summary>
        /// Récupère les secrets d'un connecteur
        /// </summary>
        public static Dictionary<string, string> GetConnectorSecrets(string connectorId)
        {
            var secrets = Secrets;
            if (secrets?.Connectors == null)
                return new Dictionary<string, string>();

            if (secrets.Connectors.TryGetValue(connectorId, out var connectorSecrets))
            {
                return connectorSecrets.Secrets ?? new Dictionary<string, string>();
            }

            return new Dictionary<string, string>();
        }

        /// <summary>
        /// Récupère un secret spécifique d'un connecteur
        /// </summary>
        public static string GetSecret(string connectorId, string secretKey)
        {
            var secrets = GetConnectorSecrets(connectorId);
            return secrets.TryGetValue(secretKey, out var value) ? value : null;
        }

        /// <summary>
        /// Récupère les secrets d'un handler
        /// </summary>
        public static Dictionary<string, string> GetHandlerSecrets(string handlerId)
        {
            var secrets = Secrets;
            if (secrets?.Handlers == null)
                return new Dictionary<string, string>();

            if (secrets.Handlers.TryGetValue(handlerId, out var handlerSecrets))
            {
                return handlerSecrets.Secrets ?? new Dictionary<string, string>();
            }

            return new Dictionary<string, string>();
        }

        /// <summary>
        /// Récupère un secret spécifique d'un handler
        /// </summary>
        public static string GetHandlerSecret(string handlerId, string secretKey)
        {
            var secrets = GetHandlerSecrets(handlerId);
            return secrets.TryGetValue(secretKey, out var value) ? value : null;
        }

        /// <summary>
        /// Récupère la clé de chiffrement du webhook SESAR
        /// </summary>
        public static string GetWebHookEncryptionKey()
        {
            return Secrets?.WebHookEncryptionKey;
        }

        /// <summary>
        /// Récupère l'IV de chiffrement du webhook SESAR
        /// </summary>
        public static string GetWebHookEncryptionIV()
        {
            return Secrets?.WebHookEncryptionIV;
        }

        /// <summary>
        /// Récupère la clé AES privée complète pour le déchiffrement des fichiers SESAR.
        /// Format : "base64Key_base64IV"
        /// </summary>
        public static string GetPrivateAESKey()
        {
            return Secrets?.PrivateAESKey;
        }

        /// <summary>
        /// Récupère la partie Key de la clé AES fichiers (avant le '_')
        /// </summary>
        public static string GetFileDecryptionKey()
        {
            return Secrets?.GetFileDecryptionKey();
        }

        /// <summary>
        /// Récupère la partie IV de la clé AES fichiers (après le '_')
        /// </summary>
        public static string GetFileDecryptionIV()
        {
            return Secrets?.GetFileDecryptionIV();
        }

        /// <summary>
        /// Force le rechargement des secrets (vide le cache mémoire).
        /// Le fichier sera re-lu et re-déchiffré au prochain accès.
        /// </summary>
        public static void ReloadSecrets()
        {
            lock (_lock)
            {
                _cachedSecrets = null;
            }
        }

        #endregion
    }
}
