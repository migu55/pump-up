using Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
public class PlayerController : MonoBehaviour
{
    private Rigidbody2D rb;
    private PlayerInput playerActions;
    private InputAction movement, focusMode;

    public float walkSpeed = 2.5f;
    public float runSpeed = 7.5f;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        playerActions = new PlayerInput();
        movement = playerActions.Gameplay.Movement;
        focusMode = playerActions.Gameplay.Focus;

        
    }

    private void Start()
    {
        CinemachineVirtualCamera virtualCamera = FindFirstObjectByType<CinemachineVirtualCamera>();
        Debug.Log(virtualCamera != null);
        virtualCamera.Follow = transform.GetChild(0).transform;
    }

    private void OnEnable()
    {
        movement.Enable();
        focusMode.Enable();
    }

    private void OnDisable()
    {
        movement.Disable();
        focusMode.Disable();
    }

    void FixedUpdate()
    {
        Vector2 moveVector = movement.ReadValue<Vector2>();
        rb.linearVelocity = moveVector * (focusMode.IsPressed() ? walkSpeed : runSpeed);
    }
}
