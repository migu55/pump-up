using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

public class ShopHandler : MonoBehaviour
{
    PlayerInput playerInput;
    InputAction interactAction;

    [SerializeField]
    GameObject shopUIReference;

    [SerializeField]
    private GameObject shopItemPrefab; 

    bool isPlayerInTrigger = false;

    private void Awake()
    {
        playerInput = new PlayerInput();
        interactAction = playerInput.Gameplay.Interact;

    }

    private void OnEnable()
    {
        interactAction.Enable();
    }

    private void OnDisable()
    {
        interactAction.Disable();
    }

    private void OnTriggerStay2D(Collider2D collision)
    {
        if (collision.CompareTag("Player"))
        {
            isPlayerInTrigger = true;
        }
    }

    private void OnTriggerExit2D(Collider2D collision)
    {
        if (collision.CompareTag("Player"))
        {
            shopUIReference.SetActive(false);
            isPlayerInTrigger = false;
        }
    }

    public void GenerateShopItems()
    {
        Dictionary<string, float> puRef = GameManager.Instance.Upgrades;

        foreach (Vector3 itemPos in Constants.LocalShopItemPositions)
        {
            string randomKey = puRef.Keys.ElementAt(Random.Range(0, puRef.Count));
            float randomUpgradeAmount = Random.Range(10, 31) / 100f;

            GameObject itemEntity = Instantiate(shopItemPrefab, shopUIReference.transform);
            itemEntity.transform.localPosition = itemPos;
            ShopItem si = itemEntity.GetComponent<ShopItem>();
            si.itemProperty = randomKey;
            si.itemValue = randomUpgradeAmount;

            int rootPrice = GameManager.Instance.Stage * Constants.BaseItemPrice;

            si.itemPrice = Random.Range(rootPrice - Constants.BaseItemRange, rootPrice + Constants.BaseItemRange);

            si.notUpdated = true;
        }

        
    }

    private void Update()
    {
        if (isPlayerInTrigger && interactAction.WasPressedThisFrame())
        {
            shopUIReference.SetActive(true);
        }
    }
}
