using System.Collections;
using UnityEngine;

public class BasicRangedEnemy : Enemy
{
    public LayerMask obstacleLayer;

    [SerializeField]
    private Projectile projectilePrefab;

    protected override void Start()
    {
        base.Start();

        MinimumAttackRange = 15.0f;

        obstacleLayer = LayerMask.GetMask("Wall", "Gate");
    }

    public override void checkAttackConditions()
    {
        if (CanAttack)
        {

            float distance = Vector2.Distance(transform.position, playerPosition.position);

            RaycastHit2D hit = Physics2D.Linecast(transform.position, playerPosition.position, obstacleLayer);


            if (distance <= MinimumAttackRange && hit != null)
            {
                Attack();
            }
        }
    }

    public override IEnumerator AttackCoroutine()
    {
        CanMove = false;
        CanAttack = false;

        Quaternion rotation = Quaternion.FromToRotation(gameObject.transform.position, playerPosition.transform.position);
        rotation.x = 0;
        rotation.y = 0;

        Projectile proj = Instantiate(projectilePrefab, transform.position, rotation);
        //launch projectile towards player
        Vector2 direction = (playerPosition.position - transform.position).normalized;
        proj.velocity = direction * ProjectileSpeed;
        yield return new WaitForSeconds(AttackCooldown);
        CanMove = true;
        CanAttack = true;
    }
}
