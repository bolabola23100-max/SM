#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class CakeProductDataGenerator
{
    private const string PrefabFolder = "Assets/_Project/Products/Prefabs/cake";
    private const string DataFolder = "Assets/_Project/Products/Data/Cake Data";
    private const string DatabasePath = "Assets/_Project/Products/Data/ProductDatabase.asset";

    [MenuItem("Tools/Supermarket/Generate Cake Product Data & Database")]
    public static void Generate()
    {
        ProductDatabase database = AssetDatabase.LoadAssetAtPath<ProductDatabase>(DatabasePath);
        if (database == null)
        {
            Debug.LogError("[Cake Data] ProductDatabase not found: " + DatabasePath);
            EditorUtility.DisplayDialog("Cake Product Data", "ProductDatabase.asset was not found. No changes were made.", "OK");
            return;
        }

        string[] prefabGuids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabFolder });
        Array.Sort(prefabGuids, StringComparer.Ordinal);

        var prefabs = new List<GameObject>();
        foreach (string guid in prefabGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab != null)
                prefabs.Add(prefab);
        }

        if (prefabs.Count == 0)
        {
            Debug.LogWarning("[Cake Data] No prefabs found in " + PrefabFolder);
            EditorUtility.DisplayDialog("Cake Product Data", "No cake prefabs were found. No changes were made.", "OK");
            return;
        }

        if (!EditorUtility.DisplayDialog("Generate Cake Product Data",
            "Create/update ProductData for " + prefabs.Count +
            " cake prefabs, link each prefab's ProductItem, and append them to the existing ProductDatabase? Existing database entries will be preserved.",
            "Generate", "Cancel"))
            return;

        Directory.CreateDirectory(DataFolder);
        int created = 0;
        int updated = 0;
        int linked = 0;
        int failed = 0;

        foreach (GameObject prefab in prefabs)
        {
            string prefabPath = AssetDatabase.GetAssetPath(prefab);
            string fileName = Path.GetFileNameWithoutExtension(prefabPath);
            string dataPath = DataFolder + "/" + fileName + ".asset";

            try
            {
                ProductData data = AssetDatabase.LoadAssetAtPath<ProductData>(dataPath);
                if (data == null)
                {
                    data = ScriptableObject.CreateInstance<ProductData>();
                    AssetDatabase.CreateAsset(data, dataPath);
                    created++;
                    InitializeDefaults(data, fileName);
                }
                else
                {
                    updated++;
                    if (string.IsNullOrWhiteSpace(data.productId))
                        data.productId = MakeId(fileName);
                    if (string.IsNullOrWhiteSpace(data.productName))
                        data.productName = MakeDisplayName(fileName);
                }

                data.category = ProductCategory.Cakes;
                data.productPrefab = prefab;
                EditorUtility.SetDirty(data);

                if (!database.Products.Contains(data))
                {
                    SerializedObject dbObject = new SerializedObject(database);
                    SerializedProperty products = dbObject.FindProperty("products");
                    if (products == null)
                        throw new Exception("ProductDatabase has no serialized 'products' list.");
                    bool alreadyPresent = false;
                    for (int i = 0; i < products.arraySize; i++)
                    {
                        if (products.GetArrayElementAtIndex(i).objectReferenceValue == data)
                        {
                            alreadyPresent = true;
                            break;
                        }
                    }
                    if (!alreadyPresent)
                    {
                        int index = products.arraySize;
                        products.InsertArrayElementAtIndex(index);
                        products.GetArrayElementAtIndex(index).objectReferenceValue = data;
                        dbObject.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(database);
                    }
                }

                GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    ProductItem item = contents.GetComponentInChildren<ProductItem>(true);
                    if (item == null)
                        item = contents.AddComponent<ProductItem>();
                    item.SetData(data);
                    PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                    linked++;
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }

                Debug.Log("[Cake Data] Linked " + fileName + " -> " + dataPath);
            }
            catch (Exception ex)
            {
                failed++;
                Debug.LogError("[Cake Data] Failed for " + fileName + ": " + ex);
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[Cake Data] Finished. Prefabs: " + prefabs.Count +
                  ", created: " + created + ", updated: " + updated +
                  ", prefab ProductItem links: " + linked + ", failed: " + failed + ".");
        EditorUtility.DisplayDialog("Cake Product Data Finished",
            "Prefabs found: " + prefabs.Count +
            "\nProductData created: " + created +
            "\nProductData updated: " + updated +
            "\nPrefab ProductItem links: " + linked +
            "\nFailed: " + failed +
            "\n\nData folder: " + DataFolder,
            "OK");
    }

    private static void InitializeDefaults(ProductData data, string fileName)
    {
        data.productId = MakeId(fileName);
        data.productName = MakeDisplayName(fileName);
        data.category = ProductCategory.Cakes;
        data.buyPrice = 1f;
        data.marketPrice = 5f;
        data.packSize = 12;
        data.columns = 3;
        data.rows = 4;
        data.layers = 1;
        data.productHeight = 0.15f;
        data.rotation = Vector3.zero;
        data.offset = Vector3.zero;
    }

    private static string MakeId(string value)
    {
        return value.Trim().ToLowerInvariant().Replace(" ", "_");
    }

    private static string MakeDisplayName(string value)
    {
        string[] words = value.Replace("_", " ").Replace("-", " ").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            if (words[i].Length > 0)
                words[i] = char.ToUpperInvariant(words[i][0]) + words[i].Substring(1);
        }
        return string.Join(" ", words);
    }
}
#endif
