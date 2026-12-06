using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class Room : MonoBehaviour
{
    public enum RoomType
    {
        Spawn,
        Combat,
        Shop,
        Boss
    }

    public int totalEnemies = 10;
    public int enemiesSpawned = 0;
    public int enemiesCleared = 0;

    [SerializeField]
    private GameObject playerPrefab;

    public bool isCleared;
    public bool isActive;
    private Spawner[] spawners;

    [SerializeField]
    public RoomType roomType;

    [Header("Room Connections")]
    public Gate[] gates;
    public List<Gate> connectedGates = new List<Gate>();


    // Start is called once before the first execution of Update after the MonoBehaviour is created
    public void Initialize()
    {
        gates = GetComponentsInChildren<Gate>(true);

        if (roomType == RoomType.Shop || roomType == RoomType.Spawn)
        {
            isCleared = true;
        }

        //if (roomType == RoomType.Shop || roomType == RoomType.Combat)
        //{
        //    gates = transform.GetChild(1).transform.GetComponentsInChildren<Gate>(true)
        //   .Where(gate => gate.AlwaysActive == false).ToArray();
        //}

        if (roomType == RoomType.Combat)
        {
            spawners = transform.GetChild(3).transform.GetComponentsInChildren<Spawner>(true);
        }

        if (roomType == RoomType.Shop)
        {
            transform.GetChild(4).gameObject.SetActive(true);
            ShopHandler sh = transform.GetChild(4).gameObject.GetComponent<ShopHandler>();
            sh.GenerateShopItems();
        }

        if (roomType == RoomType.Spawn)
        {
            Instantiate(playerPrefab, transform.position, Quaternion.identity);
        }
    }

    public void FixGates()
    {
        foreach (var gate in gates)
        {

            if (connectedGates.Contains(gate))
            {
                gate.AlwaysActive = false;
            }

            if (gate.AlwaysActive)
                gate.gameObject.SetActive(true);
            else
                gate.gameObject.SetActive(false);
        }
    }

    private void LockDoors()
    {
        foreach (var gate in gates)
        {
            if (!gate.AlwaysActive)
                gate.gameObject.SetActive(true);
        }
    }

    private void UnlockDoors()
    {
        foreach (var gate in gates)
        {
            if (!gate.AlwaysActive)
                gate.gameObject.SetActive(false);
        }
    }

    private void ActivateSpawners()
    {
        foreach (var spwn in spawners)
        {
            spwn.spawnerActive = true;
        }
    }

    private void DeactivateSpawners()
    {
        foreach (var spwn in spawners)
        {
            spwn.spawnerActive = false;
        }
    }

    private void OnTriggerEnter2D(Collider2D collision)
    {
        

        if (collision.CompareTag("Player"))
        {
            GameManager.Instance.CurrentRoomReference = this;

            if (roomType == RoomType.Shop)
            {
                MusicManager.Instance.SetRoomType(0.0f);
            }

            if (roomType == RoomType.Combat && !isCleared)
            {
                Debug.Log("Activating Room");

                isActive = true;
                LockDoors();
                ActivateSpawners();
                MusicManager.Instance.SetRoomType(2.0f);

            }
        }
    }

    //emergency
    private void OnTriggerExit2D(Collider2D collision)
    {
        if (collision.CompareTag("Player"))
        {
            MusicManager.Instance.SetRoomType(1.0f);
            GameManager.Instance.CurrentRoomReference = null;
        }
  
    }

    public bool SpawnEnemyCheck()
    {
        if (enemiesSpawned < totalEnemies)
        {
            enemiesSpawned++;
            return true;
        }
        
        return false;
    }


    // Update is called once per frame
    void Update()
    {
        if (isActive)
        {

            if (enemiesCleared >= totalEnemies)
            {
                isCleared = true;
                UnlockDoors();
                DeactivateSpawners();
                isActive = false;
                MusicManager.Instance.SetRoomType(1.0f);
            }
        }
    }
}
