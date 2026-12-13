using UnityEngine;
using UnityEngine.InputSystem;

public class PauseManager : MonoBehaviour
{
    public bool atRootMenu = true;

    [SerializeField]
    private GameObject rootMenuPanel;

    [SerializeField]
    private GameObject subMenuPanel;

    public static PauseManager Instance { get; private set; }

    InputAction pauseAction;
    PlayerInput playerInput;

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

        playerInput = new PlayerInput();
        pauseAction = playerInput.Gameplay.Pause;
    }

    private void OnEnable()
    {
        pauseAction.Enable();
        pauseAction.performed += handleKey;
    }

    private void OnDisable()
    {
        pauseAction.Disable();
    }

    public void handleKey(InputAction.CallbackContext obj)
    {
        if (!GameManager.Instance.inGameplayScene) return;

        if (GameManager.Instance.GamePaused)
        {
            if (atRootMenu)
            {   
                GameManager.Instance.TogglePause();
                rootMenuPanel.SetActive(false);
            } else
            {
                subMenuPanel.SetActive(false);
                atRootMenu = true;
            }
        } else
        {
            GameManager.Instance.TogglePause();
            rootMenuPanel.SetActive(true);
        }
    }

    // Update is called once per frame
    void Update()
    {

    }
}
