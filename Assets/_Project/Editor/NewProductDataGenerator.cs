using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class NewProductDataGenerator
{
    private const string BakeryPrefabFolder = "Assets/_Project/Products/Prefabs/bakery";
    private const string FridgePrefabFolder = "Assets/_Project/Products/Prefabs/Fridge";
    private const string BakeryDataFolder = "Assets/_Project/Products/Data/Bakery Data";
    private const string FridgeDataFolder = "Assets/_Project/Products/Data/Fridge Data";

    [MenuItem("Tools/Supermarket/Generate Bakery And Fridge Product Data")]
    private static void GenerateAll()
    {
        if (!EditorUtility.DisplayDialog(
                "Generate Product Data",
                "Create ProductData assets for all prefabs in Bakery and Fridge? Existing assets will be kept.",
                "Generate", "Cancel"))
            return;

        EnsureFolder(BakeryDataFolder);
        EnsureFolder(FridgeDataFolder);

        int bakeryCreated = GenerateFolder(BakeryPrefabFolder, BakeryDataFolder, ProductCategory.Bakery);
        int fridgeCreated = GenerateFolder(FridgePrefabFolder, FridgeDataFolder, ProductCategory.Fridge);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        EditorUtility.DisplayDialog(
            "Product Data Complete",
            $"Created {bakeryCreated} Bakery assets and {fridgeCreated} Fridge assets.\nExisting assets were skipped.",
            "OK");
    }

    private static int GenerateFolder(string prefabFolder, string dataFolder, ProductCategory category)
    {
        if (!AssetDatabase.IsValidFolder(prefabFolder))
        {
            Debug.LogWarning($"Product prefab folder not found: {prefabFolder}");
            return 0;
        }

        int created = 0;
        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { prefabFolder });

        foreach (string guid in guids)
        {
            string prefabPath = AssetDatabase.GUIDToAssetPath(guid);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                continue;

            string fileName = Path.GetFileNameWithoutExtension(prefabPath);
            string assetPath = $"{dataFolder}/{fileName}.asset";

            if (AssetDatabase.LoadAssetAtPath<ProductData>(assetPath) != null)
                continue;

            ProductData data = ScriptableObject.CreateInstance<ProductData>();
            data.name = fileName;
            data.productId = fileName.ToLowerInvariant();
            data.productName = ToDisplayName(fileName);
            data.category = category;
            data.productPrefab = prefab;
            data.productIcon = null;

            // Match the standard Shelf ProductData defaults.
            data.buyPrice = 1f;
            data.marketPrice = 5f;
            data.packSize = 12;
            data.columns = 3;
            data.rows = 4;
            data.layers = 1;
            data.productHeight = 0.15f;
            data.rotation = new Vector3(0f, 90f, 0f);
            data.offset = Vector3.zero;

            AssetDatabase.CreateAsset(data, assetPath);
            created++;
        }

        return created;
    }

    private static string ToDisplayName(string value)
    {
        string[] words = value.Replace('-', '_').Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            string word = words[i];
            words[i] = word.Length == 0
                ? word
                : char.ToUpperInvariant(word[0]) + word.Substring(1);
        }

        return string.Join(" ", words);
    }

    private static void EnsureFolder(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath))
            return;

        string parent = Path.GetDirectoryName(folderPath)?.Replace('\\', '/');
        string folderName = Path.GetFileName(folderPath);

        if (string.IsNullOrEmpty(parent) || !AssetDatabase.IsValidFolder(parent))
            throw new DirectoryNotFoundException($"Parent folder does not exist: {parent}");

        AssetDatabase.CreateFolder(parent, folderName);
    }
}
