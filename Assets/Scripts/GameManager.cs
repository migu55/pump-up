using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class GameManager : MonoBehaviour
{
    public float Energy = 100.0f;
    public float MaxEnergy = 100.0f;
    public int Money = 0;
    public int Stage = 1;

    public bool inGameplayScene = true;
    public bool GamePaused = false;

    public Dictionary<string, float> Upgrades = new Dictionary<string, float>();

    public Room CurrentRoomReference = null;

    // The public static property that other scripts access
    public static GameManager Instance { get; private set; }

    private void Awake()
    {
        // Enforce the Singleton pattern
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject); // Clear out the duplicate
            return;
        }

        Instance = this;

        // Optional: Keep the singleton alive across scene changes
        DontDestroyOnLoad(gameObject);

        // Instantiate the Upgrades dictionary with default values
        Upgrades["Weapon Damage"] = 1;
        Upgrades["Weapon Reload"] = 1;
        Upgrades["Max Energy"] = 1;
        Upgrades["Player Speed"] = 1;
        Upgrades["Parry Window"] = 1;
    }

    public void TogglePause()
    {
        if (!inGameplayScene) return;

        if (!GamePaused)
        {
            GamePaused = true;
            Time.timeScale = 0f; // Pause the game
        } else // make sure we only resume if we're at the root menu
        {
            GamePaused = false;
            Time.timeScale = 1f; // Resume the game
        }
    }

    public bool ApplyUpgrade(string upgrade, float amount)
    {
        if (Upgrades.ContainsKey(upgrade))
        {
            Upgrades[upgrade] += amount;

            switch (upgrade)
            {
                // case "Weapon Damage" // has to be handled in the weapon script
                case "Weapon Reload":
                    // Assuming you have a reference to the weapon script
                    Weapon weapon = FindAnyObjectByType<Weapon>();
                    if (weapon != null)
                    {
                        weapon.reloadTime *= Upgrades[upgrade];
                    }
                    break;
                case "Max Energy":
                    MaxEnergy *= Upgrades[upgrade];
                    Energy = Mathf.Clamp(Energy, 0, MaxEnergy);
                    break;
                case "Player Speed":
                    PlayerController playerController = FindAnyObjectByType<PlayerController>();
                    if (playerController != null)
                    {
                        playerController.runSpeed *= Upgrades[upgrade];
                    }
                    break;
                case "Parry Window":
                    ParryTriggerHandler parryHandler = FindAnyObjectByType<ParryTriggerHandler>();
                    if (parryHandler != null)
                    {
                        parryHandler.parryDuration *= Upgrades[upgrade];
                    }
                    break;
            }
            return true;
        }
        else
        {
            Debug.LogWarning($"Upgrade '{upgrade}' does not exist.");
            return false;
        }
    }

    public void AddEnergy(float energy)
    {
        Energy = Mathf.Clamp(Energy + energy, 0, MaxEnergy);
    }

    // Update is called once per frame
    void Update()
    {
        Energy = Mathf.Clamp(Energy - Time.deltaTime * 0.75f, 0, MaxEnergy); // Decrease energy over time
    }
}
