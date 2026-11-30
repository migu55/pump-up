using System.Collections.Generic;
using UnityEngine;

public class Constants
{
    public static readonly Dictionary<string, string> ShopItemNames = new Dictionary<string, string>
    {
        { "Weapon Damage", "DMG" },
        { "Weapon Reload", "RLD" },
        { "Max Energy", "ENG" },
        { "Player Speed", "SPD" },
        { "Parry Window", "PAR" }
    };

    public static readonly List<Vector3> LocalShopItemPositions = new List<Vector3> {
        new(-3.0f, 2.5f, 0),
        new(3.0f, 2.5f, 0),
        new(-3.0f, -2.5f, 0),
        new(3.0f, -2.5f, 0),
    };

    public static readonly int BaseItemPrice = 15; 
    public static readonly int BaseItemRange = 5; 

}
