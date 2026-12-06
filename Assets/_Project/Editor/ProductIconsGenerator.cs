#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class ProductIconsGenerator
{
    private const string DataFolder = "Assets/_Project/Products/Data";
    private const string IconFolder = "Assets/_Project/Products/Icons";
    private const int IconSize = 512;

    private static List<ProductData> queue;
    private static int index;
    private static int generated;
    private static int failed;
    private static double waitStarted;
    private static bool running;

    [MenuItem("Tools/Supermarket/Generate All Product Icons")]
    public static void GenerateAll()
    {
        string[] guids = AssetDatabase.FindAssets("t:ProductData", new[] { DataFolder });
        var products = new List<ProductData>();
        foreach (string guid in guids)
        {
            ProductData data = AssetDatabase.LoadAssetAtPath<ProductData>(AssetDatabase.GUIDToAssetPath(guid));
            if (data != null) products.Add(data);
        }

        if (products.Count == 0)
        {
            Debug.LogWarning("[Product Icons] No ProductData assets found.");
            return;
        }

        if (!EditorUtility.DisplayDialog("Generate Product Icons",
            "Generate icons using Unity's own prefab preview renderer for " + products.Count +
            " products? This replaces the custom camera method.", "Generate", "Cancel"))
            return;

        Directory.CreateDirectory(IconFolder);
        queue = products;
        index = generated = failed = 0;
        running = true;
        waitStarted = EditorApplication.timeSinceStartup;
        EditorApplication.update += ProcessNext;
        Debug.Log("[Product Icons] Started Unity Asset Preview generation for " + queue.Count + " products.");
    }

    [MenuItem("Tools/Supermarket/Generate Selected Product Icon")]
    public static void GenerateSelected()
    {
        ProductData data = Selection.activeObject as ProductData;
        if (data == null || data.productPrefab == null)
        {
            Debug.LogWarning("[Product Icons] Select a ProductData asset with Product Prefab assigned.");
            return;
        }

        Directory.CreateDirectory(IconFolder);
        queue = new List<ProductData> { data };
        index = generated = failed = 0;
        running = true;
        waitStarted = EditorApplication.timeSinceStartup;
        EditorApplication.update += ProcessNext;
        Debug.Log("[Product Icons] Started preview generation for " + data.name + ".");
    }

    private static void ProcessNext()
    {
        if (!running) return;

        if (index >= queue.Count)
        {
            Finish();
            return;
        }

        ProductData data = queue[index];
        EditorUtility.DisplayProgressBar("Generating Product Icons",
            data.productName + " (" + (index + 1) + "/" + queue.Count + ")",
            (float)index / queue.Count);

        if (data.productPrefab == null)
        {
            Debug.LogError("[Product Icons] " + data.name + " has no Product Prefab.");
            failed++;
            Advance();
            return;
        }

        // Unity renders prefab previews with its own model importer, materials and shader handling.
        // This avoids the custom preview camera/render-pipeline mismatch.
        Texture2D preview = AssetPreview.GetAssetPreview(data.productPrefab);
        if (preview == null || AssetPreview.IsLoadingAssetPreview(data.productPrefab.GetInstanceID()))
        {
            if (EditorApplication.timeSinceStartup - waitStarted < 15.0)
                return;

            Debug.LogError("[Product Icons] Unity preview timed out for " + data.name + ".");
            failed++;
            Advance();
            return;
        }

        try
        {
            SavePreview(data, preview);
            generated++;
        }
        catch (Exception ex)
        {
            failed++;
            Debug.LogException(ex);
        }
        Advance();
    }

    private static void SavePreview(ProductData data, Texture2D preview)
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

            string fileName = MakeSafeFileName(string.IsNullOrWhiteSpace(data.productId) ? data.name : data.productId);
            string path = IconFolder + "/" + fileName + ".png";
            File.WriteAllBytes(path, copy.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.maxTextureSize = IconSize;
                importer.SaveAndReimport();
            }

            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null) throw new Exception("Unity could not import generated PNG as Sprite.");

            SerializedObject serialized = new SerializedObject(data);
            SerializedProperty icon = serialized.FindProperty("productIcon");
            if (icon == null) throw new Exception("ProductData has no productIcon property.");
            icon.objectReferenceValue = sprite;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(data);
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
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
        Debug.Log("[Product Icons] Finished using Unity Asset Preview. Generated: " + generated + ", failed: " + failed + ".");
        EditorUtility.DisplayDialog("Product Icons Finished",
            "Generated: " + generated + "\nFailed: " + failed, "OK");
        queue = null;
    }

    private static string MakeSafeFileName(string value)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars())
            value = value.Replace(invalid.ToString(), "_");
        return value.Trim().Replace(" ", "_");
    }
}
#endif
