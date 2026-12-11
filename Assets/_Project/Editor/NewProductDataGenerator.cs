using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class NewProductDataGenerator
{
    private const string BakeryPrefabFolder = "Assets/_Project/Products/Prefabs/bakery";
    private const string FridgePrefabFolder = "Assets/_Project/Products/Prefabs/Fridge";
    private const string Fridge1PrefabFolder = "Assets/_Project/Products/Prefabs/fridge1";
    private const string BakeryDataFolder = "Assets/_Project/Products/Data/Bakery Data";
    private const string FridgeDataFolder = "Assets/_Project/Products/Data/Fridge Data";
    private const string ProductDatabasePath = "Assets/_Project/Products/Data/ProductDatabase.asset";

    [MenuItem("Tools/Supermarket/Generate And Link Bakery And Fridge Data")]
    private static void GenerateAll()
    {
        if (!EditorUtility.DisplayDialog(
                "Generate And Link Product Data",
                "Create or update ProductData assets, connect each asset to its prefab, and assign the data to the prefab's ProductItem component?",
                "Generate & Link", "Cancel"))
            return;

        EnsureFolder(BakeryDataFolder);
        EnsureFolder(FridgeDataFolder);

        ProductDatabase database = AssetDatabase.LoadAssetAtPath<ProductDatabase>(ProductDatabasePath);
        if (database == null)
        {
            EditorUtility.DisplayDialog(
                "Product Database Missing",
                $"Could not find ProductDatabase at: {ProductDatabasePath}",
                "OK");
            return;
        }

        int bakeryLinked = GenerateAndLinkFolder(BakeryPrefabFolder, BakeryDataFolder, ProductCategory.Bakery, database);
        int fridgeLinked = GenerateAndLinkFolder(FridgePrefabFolder, FridgeDataFolder, ProductCategory.Fridge, database);
        int fridge1Linked = GenerateAndLinkFolder(Fridge1PrefabFolder, FridgeDataFolder, ProductCategory.Fridge, database);

        EditorUtility.SetDirty(database);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        EditorUtility.DisplayDialog(
            "Product Data Complete",
            $"Bakery linked: {bakeryLinked}\nFridge linked: {fridgeLinked}\nFridge1 linked: {fridge1Linked}\n\nEach ProductData references its prefab, and each prefab's ProductItem references its ProductData.",
            "OK");
    }

    private static int GenerateAndLinkFolder(string prefabFolder, string dataFolder, ProductCategory category, ProductDatabase database)
    {
        if (!AssetDatabase.IsValidFolder(prefabFolder))
        {
            Debug.LogWarning($"Product prefab folder not found: {prefabFolder}");
            return 0;
        }

        int linked = 0;
        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { prefabFolder });

        foreach (string guid in guids)
        {
            string prefabPath = AssetDatabase.GUIDToAssetPath(guid);
            GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefabAsset == null)
                continue;

            string fileName = Path.GetFileNameWithoutExtension(prefabPath);
            string dataPath = $"{dataFolder}/{fileName}.asset";

            ProductData data = AssetDatabase.LoadAssetAtPath<ProductData>(dataPath);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<ProductData>();
                data.name = fileName;
                AssetDatabase.CreateAsset(data, dataPath);
            }

            // Keep an existing ProductData asset, but make sure its identity and prefab link are correct.
            data.productId = fileName.ToLowerInvariant();
            data.productName = ToDisplayName(fileName);
            data.category = category;
            data.productPrefab = prefabAsset;

            // Match the established Shelf ProductData defaults for newly created assets only.
            if (data.buyPrice <= 0f) data.buyPrice = 1f;
            if (data.marketPrice <= 0f) data.marketPrice = 5f;
            if (data.packSize < 1) data.packSize = 12;
            if (data.columns < 1) data.columns = 3;
            if (data.rows < 1) data.rows = 4;
            if (data.layers < 1) data.layers = 1;
            if (data.productHeight <= 0f) data.productHeight = 0.15f;

            EditorUtility.SetDirty(data);
            AddToDatabase(database, data);

            // Assign this ProductData directly to the ProductItem stored in the prefab asset.
            GameObject prefabContents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                ProductItem item = prefabContents.GetComponentInChildren<ProductItem>(true);
                if (item == null)
                    item = prefabContents.AddComponent<ProductItem>();

                item.SetData(data);
                PrefabUtility.SaveAsPrefabAsset(prefabContents, prefabPath);
                linked++;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabContents);
            }
        }

        return linked;
    }

    private static void AddToDatabase(ProductDatabase database, ProductData data)
    {
        if (database == null || data == null)
            return;

        SerializedObject serializedDatabase = new SerializedObject(database);
        SerializedProperty productsProperty = serializedDatabase.FindProperty("products");
        if (productsProperty == null || !productsProperty.isArray)
        {
            Debug.LogError("[NewProductDataGenerator] ProductDatabase.products list was not found.");
            return;
        }

        for (int i = 0; i < productsProperty.arraySize; i++)
        {
            if (productsProperty.GetArrayElementAtIndex(i).objectReferenceValue == data)
                return;
        }

        int newIndex = productsProperty.arraySize;
        productsProperty.InsertArrayElementAtIndex(newIndex);
        productsProperty.GetArrayElementAtIndex(newIndex).objectReferenceValue = data;
        serializedDatabase.ApplyModifiedProperties();
        EditorUtility.SetDirty(database);
    }

    private static string ToDisplayName(string value)
    {
        string[] words = value.Replace('-', '_').Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            string word = words[i];
            words[i] = word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word.Substring(1);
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