using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class ShopItem : MonoBehaviour
{
    public string itemProperty;
    public float itemValue;
    public int itemPrice;
    public bool notUpdated = false;

    public float Health = 100.0f;

    [SerializeField]
    private TMPro.TextMeshProUGUI itemNameText;

    [SerializeField]
    private TMPro.TextMeshProUGUI itemPriceText;

    [SerializeField]
    private Image itemImage;

    void DoPurchase()
    {
        if (GameManager.Instance.ApplyUpgrade(itemProperty, itemValue))
        {
            GameManager.Instance.Money -= itemPrice;
            Destroy(gameObject);
        } else
        {
            //error
        }
        
    }

    // Update is called once per frame
    void Update()
    {
        if (notUpdated)
        {
            itemNameText.text = Constants.ShopItemNames[itemProperty];
            itemPriceText.text = "$" + itemPrice;
            //how do we get this image dawg
            notUpdated = false;
        }

        if (Health <= 0)
        {
            if (GameManager.Instance.Money >= itemPrice)
            {
                DoPurchase();
            } else
            {
                //show error feedback
            }
            
        }
    }
}
