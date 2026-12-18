#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class FurnitureShopIconsGenerator
{
    private const string CatalogPath = "Assets/_Project/Prefabs/Furniture/data/FurnitureShopCatalog.asset";
    private const string IconFolder = "Assets/_Project/Prefabs/Furniture/Icons";
    private const int IconSize = 512;
    private static FurnitureShopCatalog catalog;
    private static List<FurnitureShopItem> queue;
    private static int index;
    private static int generated;
    private static int failed;
    private static double waitStarted;
    private static bool running;

    [MenuItem("Tools/Supermarket/Generate Furniture Shop Icons")]
    public static void GenerateAll()
    {
        catalog = AssetDatabase.LoadAssetAtPath<FurnitureShopCatalog>(CatalogPath);
        if (catalog == null)
        {
            Debug.LogError("[Furniture Icons] FurnitureShopCatalog not found at: " + CatalogPath);
            return;
        }

        queue = new List<FurnitureShopItem>();
        foreach (FurnitureShopItem item in catalog.items)
        {
            if (item != null && item.prefab != null)
                queue.Add(item);
        }

        if (queue.Count == 0)
        {
            Debug.LogWarning("[Furniture Icons] No valid shop items with prefabs were found.");
            return;
        }

        if (!EditorUtility.DisplayDialog("Generate Furniture Shop Icons",
            "Generate icons only for the " + queue.Count +
            " furniture items listed in FurnitureShopCatalog? Existing icons will be replaced.",
            "Generate", "Cancel"))
            return;

        Directory.CreateDirectory(IconFolder);
        index = generated = failed = 0;
        running = true;
        waitStarted = EditorApplication.timeSinceStartup;
        EditorApplication.update += ProcessNext;
        Debug.Log("[Furniture Icons] Started generation for " + queue.Count + " shop items.");
    }

    private static void ProcessNext()
    {
        if (!running)
            return;

        if (index >= queue.Count)
        {
            Finish();
            return;
        }

        FurnitureShopItem item = queue[index];
        EditorUtility.DisplayProgressBar("Generating Furniture Shop Icons",
            item.itemName + " (" + (index + 1) + "/" + queue.Count + ")",
            (float)index / queue.Count);

        Texture2D preview = AssetPreview.GetAssetPreview(item.prefab);
        if (preview == null || AssetPreview.IsLoadingAssetPreview(item.prefab.GetEntityId()))
        {
            if (EditorApplication.timeSinceStartup - waitStarted < 15.0)
                return;

            Debug.LogError("[Furniture Icons] Unity preview timed out for: " + item.itemName);
            failed++;
            Advance();
            return;
        }

        try
        {
            SavePreview(item, preview);
            generated++;
            Debug.Log("[Furniture Icons] Generated: " + item.itemName);
        }
        catch (Exception ex)
        {
            failed++;
            Debug.LogException(ex);
        }

        Advance();
    }

    private static void SavePreview(FurnitureShopItem item, Texture2D preview)
    {
        RenderTexture rt = RenderTexture.GetTemporary(IconSize, IconSize, 0, RenderTextureFormat.ARGB32);
        Texture2D copy = null;
        RenderTexture previous = RenderTexture.active;
        try
        {
            Graphics.Blit(preview, rt);
            RenderTexture.active = rt;
            copy = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, false, false);
            copy.ReadPixels(new Rect(0, 0, IconSize, IconSize), 0, 0);
            copy.Apply();

            string safeName = MakeSafeFileName(string.IsNullOrWhiteSpace(item.itemName)
                ? item.prefab.name
                : item.itemName);
            string path = IconFolder + "/" + safeName + ".png";
            File.WriteAllBytes(path, copy.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
                throw new Exception("Could not create TextureImporter for " + path);

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = IconSize;
            importer.SaveAndReimport();

            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
                throw new Exception("Unity could not import generated PNG as Sprite: " + path);

            item.icon = sprite;
            EditorUtility.SetDirty(catalog);
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            if (copy != null)
                UnityEngine.Object.DestroyImmediate(copy);
        }
    }

    private static void Advance()
    {
        index++;
        waitStarted = EditorApplication.timeSinceStartup;
    }

    private static void Finish()
    {
        running = false;
        EditorApplication.update -= ProcessNext;
        EditorUtility.ClearProgressBar();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[Furniture Icons] Finished. Generated: " + generated + ", failed: " + failed + ".");
        EditorUtility.DisplayDialog("Furniture Icons Finished",
            "Generated: " + generated + "\nFailed: " + failed, "OK");
        queue = null;
        catalog = null;
    }

    private static string MakeSafeFileName(string value)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars())
            value = value.Replace(invalid.ToString(), "_");
        return value.Trim().Replace(" ", "_");
    }
}
#endif
