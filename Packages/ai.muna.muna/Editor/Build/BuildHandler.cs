/* 
*   Muna
*   Copyright © 2026 NatML Inc. All rights reserved.
*/

#nullable enable

using MunaClient = Muna.Muna;
using EmbedAttribute = Muna.Muna.EmbedAttribute;

namespace Muna.Editor.Build {

    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEditor.Build.Reporting;
    using UnityEngine;
    using Internal;

    internal abstract class BuildHandler : IPreprocessBuildWithReport {
    
        #region --Client API--
        internal struct Embed {
            public string url;
            public string? accessKey;
            public string[] tags;
        }

        protected abstract BuildTarget[] targets { get; }
        public virtual int callbackOrder => -1_000_000; // run very early, but not too early ;)

        protected abstract MunaSettings CreateSettings(BuildReport report);

        internal static Embed[] GetEmbeds() {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            var types = assemblies.SelectMany(assembly => assembly.GetTypes()).ToArray();
            var defaultEmbeds = types
                .SelectMany(type => Attribute.GetCustomAttributes(type, typeof(EmbedAttribute)))
                .Cast<EmbedAttribute>()
                .Select(embed => new Embed {
                    url = MunaClient.URL,
                    accessKey = MunaProjectSettings.instance.accessKey,
                    tags = embed.tags
                })
                .ToArray();
            var properties = types
                .SelectMany(type => { // thanks Jamie!
                    try {
                        return type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    }
                    catch (Exception ex) {
                        Debug.LogWarning($"Muna: Failed to inspect type {type} for predictor embeds with exception: {ex.Message}. Predictions might fail at runtime.");
                        return new PropertyInfo[0];
                    }
                })
                .Where(property =>
                    Attribute.IsDefined(property, typeof(EmbedAttribute)) &&
                    property.PropertyType == typeof(MunaClient)
                );
            var embeds = new List<Embed>(defaultEmbeds);
            foreach (var property in properties) {
                var getter = CreateDelegateForProperty<MunaClient>(property);
                var muna = getter?.Invoke();
                if (muna == null)
                    continue;
                var attribute = property.GetCustomAttribute<EmbedAttribute>()!;
                embeds.Add(new Embed {
                    url = muna.client.url,
                    accessKey = muna.client.accessKey,
                    tags = attribute.tags
                });
            }
            return embeds.ToArray();
        }
        #endregion


        #region --Operations--
        protected const string CachePath = @"Assets/__MUNA_DELETE_THIS__";

        void IPreprocessBuildWithReport.OnPreprocessBuild(BuildReport report) {
            if (!targets.Contains(report.summary.platform))
                return;
            var settings = CreateSettings(report);
            EditorApplication.update += FailureListener;
            ClearSettings();
            EmbedSettings(settings);
        }

        private void FailureListener() {
            if (BuildPipeline.isBuildingPlayer)
                return;
            ClearSettings();
            EditorApplication.update -= FailureListener;
        }
        #endregion


        #region --Utilities--

        private static void EmbedSettings(MunaSettings settings) {
            Directory.CreateDirectory(CachePath);
            AssetDatabase.CreateAsset(settings, $"{CachePath}/Muna.asset");
            var assets = PlayerSettings.GetPreloadedAssets()?.ToList() ?? new List<UnityEngine.Object>();
            assets.Add(settings);
            PlayerSettings.SetPreloadedAssets(assets.ToArray());
        }

        private static void ClearSettings() {
            var assets = PlayerSettings.GetPreloadedAssets()?.ToList();
            if (assets != null) {
                assets.RemoveAll(asset => asset && asset.GetType() == typeof(MunaSettings));
                PlayerSettings.SetPreloadedAssets(assets.ToArray());
            }
            AssetDatabase.DeleteAsset(CachePath);
        }

        private static Func<T>? CreateDelegateForProperty<T>(PropertyInfo property) {
            var getter = property.GetGetMethod(true);
            return getter != null && getter.ReturnType == typeof(T) ?
                (Func<T>)Delegate.CreateDelegate(typeof(Func<T>), getter) :
                null;
        }
        #endregion
    }
}