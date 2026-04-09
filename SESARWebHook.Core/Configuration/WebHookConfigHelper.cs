using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;

namespace SESARWebHook.Core.Configuration
{
    /// <summary>
    /// Helper pour accéder aux configurations du WebHook.
    ///
    /// ARCHITECTURE SIMPLIFIÉE :
    /// - Toutes les données sensibles (clés webhook, API keys, etc.) sont dans connectors.secrets.json
    ///   → Protégé par DPAPI via SecureConfigManager
    /// - Les paramètres non-sensibles (Enabled, OutputPath, etc.) restent dans Web.config
    /// - Plus besoin de fichier .seek séparé
    /// </summary>
    public static class WebHookConfigHelper
    {
        private static Dictionary<string, Dictionary<string, string>> _connectorSettingsCache = new Dictionary<string, Dictionary<string, string>>();

        #region Clés SESAR (depuis connectors.secrets.json protégé par DPAPI)

        /// <summary>
        /// Clé de déchiffrement du WebHook (depuis connectors.secrets.json)
        /// </summary>
        public static string WebHookKey
        {
            get
            {
                return SecureConfigManager.GetWebHookEncryptionKey();
            }
        }

        /// <summary>
        /// IV de déchiffrement du WebHook (depuis connectors.secrets.json)
        /// </summary>
        public static string WebHookIV
        {
            get
            {
                return SecureConfigManager.GetWebHookEncryptionIV();
            }
        }

        #endregion

        #region Configuration générale

        /// <summary>
        /// Entropie pour la protection des données (Base64, depuis Web.config)
        /// </summary>
        public static string FileEntropy
        {
            get
            {
                return ConfigurationManager.AppSettings["FileEntropy"];
            }
        }

        /// <summary>
        /// Connecteur par défaut
        /// </summary>
        public static string DefaultConnectorId
        {
            get
            {
                return ConfigurationManager.AppSettings["DefaultConnectorId"] ?? "filesystem";
            }
        }

        /// <summary>
        /// Activer les logs détaillés
        /// </summary>
        public static bool EnableDetailedLogging
        {
            get
            {
                var value = ConfigurationManager.AppSettings["EnableDetailedLogging"];
                return !string.IsNullOrEmpty(value) && bool.TryParse(value, out var result) && result;
            }
        }

        /// <summary>
        /// Chemin des logs
        /// </summary>
        public static string LogPath
        {
            get
            {
                return ConfigurationManager.AppSettings["LogPath"] ?? @"C:\SESARWebHook\Logs\";
            }
        }

        /// <summary>
        /// Chemin vers le dossier des handlers
        /// </summary>
        public static string HandlersPath
        {
            get
            {
                var customPath = ConfigurationManager.AppSettings["HandlersPath"];
                if (!string.IsNullOrEmpty(customPath))
                    return customPath;

                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Handlers");
            }
        }

        #endregion

        #region Configuration des connecteurs

        /// <summary>
        /// Vérifie si un connecteur est activé (depuis Web.config)
        /// </summary>
        public static bool IsConnectorEnabled(string connectorId)
        {
            var enabledSetting = ConfigurationManager.AppSettings[$"Connector:{connectorId}:Enabled"];
            return !string.IsNullOrEmpty(enabledSetting) &&
                   bool.TryParse(enabledSetting, out var enabled) && enabled;
        }

        /// <summary>
        /// Récupère les paramètres d'un connecteur.
        /// Fusionne les paramètres de Web.config (non-sensibles) avec les secrets du fichier JSON (sensibles).
        ///
        /// SOURCES :
        /// - Web.config : Connector:{id}:{param} → paramètres non-sensibles (OutputPath, Enabled, etc.)
        /// - connectors.secrets.json : secrets chiffrés avec DPAPI (ClientSecret, ApiKey, etc.)
        /// </summary>
        public static Dictionary<string, string> GetConnectorSettings(string connectorId)
        {
            if (_connectorSettingsCache.ContainsKey(connectorId))
            {
                return _connectorSettingsCache[connectorId];
            }

            var settings = new Dictionary<string, string>();

            // 1. Lire les paramètres non-sensibles depuis Web.config
            var prefix = $"Connector:{connectorId}:";
            foreach (string key in ConfigurationManager.AppSettings.AllKeys)
            {
                if (key.StartsWith(prefix))
                {
                    var settingKey = key.Substring(prefix.Length);
                    var value = ConfigurationManager.AppSettings[key];
                    settings[settingKey] = value;
                }
            }

            // 2. Fusionner avec les secrets du fichier JSON chiffré
            var secrets = SecureConfigManager.GetConnectorSecrets(connectorId);
            foreach (var secret in secrets)
            {
                settings[secret.Key] = secret.Value;
            }

            _connectorSettingsCache[connectorId] = settings;
            return settings;
        }

        #endregion

        #region Configuration des handlers

        /// <summary>
        /// Vérifie si un handler est activé (depuis Web.config)
        /// </summary>
        public static bool IsHandlerEnabled(string handlerId)
        {
            var enabledSetting = ConfigurationManager.AppSettings[$"Handler:{handlerId}:Enabled"];
            return !string.IsNullOrEmpty(enabledSetting) &&
                   bool.TryParse(enabledSetting, out var enabled) && enabled;
        }

        /// <summary>
        /// Récupère les paramètres d'un handler.
        /// Fusionne les paramètres de Web.config (non-sensibles) avec les secrets du fichier JSON (sensibles).
        ///
        /// SOURCES :
        /// - Web.config : Handler:{id}:{param} → paramètres non-sensibles
        /// - connectors.secrets.json : section Handlers → secrets chiffrés avec DPAPI
        /// </summary>
        public static Dictionary<string, string> GetHandlerSettings(string handlerId)
        {
            var settings = new Dictionary<string, string>();

            // 1. Lire les paramètres non-sensibles depuis Web.config
            var prefix = $"Handler:{handlerId}:";
            foreach (string key in ConfigurationManager.AppSettings.AllKeys)
            {
                if (key.StartsWith(prefix))
                {
                    var settingKey = key.Substring(prefix.Length);
                    var value = ConfigurationManager.AppSettings[key];
                    settings[settingKey] = value;
                }
            }

            // 2. Fusionner avec les secrets du fichier JSON chiffré
            var secrets = SecureConfigManager.GetHandlerSecrets(handlerId);
            foreach (var secret in secrets)
            {
                settings[secret.Key] = secret.Value;
            }

            return settings;
        }

        #endregion

        #region Cache

        /// <summary>
        /// Vide le cache des configurations
        /// </summary>
        public static void ClearCache()
        {
            _connectorSettingsCache.Clear();
            SecureConfigManager.ReloadSecrets();
        }

        #endregion
    }
}
