using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class FurnitureShopItem
{
    public string itemName = "Shelf";
    [Min(0)] public float price = 100;
    public Sprite icon;
    public GameObject prefab;
}

[CreateAssetMenu(fileName = "FurnitureShopCatalog", menuName = "Supermarket/Furniture Shop Catalog")]
public class FurnitureShopCatalog : ScriptableObject
{
    public List<FurnitureShopItem> items = new List<FurnitureShopItem>();
}
