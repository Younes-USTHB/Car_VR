using UnityEngine;

namespace CarVR
{
    /// <summary>
    /// Remplace le script conducteur de MVC (DLL fermée) : pose les mains du conducteur sur les pivots du volant
    /// (LeftHandPivot / RightHandPivot, animés par l'Animator du volant) et ses pieds sur les pédales.
    /// À mettre sur le même GameObject que l'Animator (humanoïde) du conducteur, avec "IK Pass" coché dans son controller.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class CarVRDriverIK : MonoBehaviour
    {
        [Header("Mains (pivots enfants du volant)")]
        public Transform leftHandTarget;
        public Transform rightHandTarget;

        [Header("Pieds (optionnel)")]
        public Transform leftFootTarget;
        public Transform rightFootTarget;

        [Range(0f, 1f)] public float handWeight = 1f;
        [Range(0f, 1f)] public float footWeight = 1f;

        [Header("VR")]
        [Tooltip("Cache la tête du conducteur (la caméra VR est à sa place) : on garde le corps et les bras.")]
        public bool hideHead = true;

        Animator animator;
        Transform head;

        void Awake()
        {
            animator = GetComponent<Animator>();
            if (animator != null && animator.isHuman) head = animator.GetBoneTransform(HumanBodyBones.Head);
        }

        void LateUpdate()
        {
            if (head != null) head.localScale = hideHead ? Vector3.zero : Vector3.one;
        }

        void OnAnimatorIK(int layerIndex)
        {
            if (animator == null || !animator.isHuman) return;
            Set(AvatarIKGoal.LeftHand, leftHandTarget, handWeight);
            Set(AvatarIKGoal.RightHand, rightHandTarget, handWeight);
            Set(AvatarIKGoal.LeftFoot, leftFootTarget, footWeight);
            Set(AvatarIKGoal.RightFoot, rightFootTarget, footWeight);
        }

        void Set(AvatarIKGoal goal, Transform target, float weight)
        {
            if (target == null || weight <= 0f)
            {
                animator.SetIKPositionWeight(goal, 0f);
                animator.SetIKRotationWeight(goal, 0f);
                return;
            }
            animator.SetIKPositionWeight(goal, weight);
            animator.SetIKRotationWeight(goal, weight);
            animator.SetIKPosition(goal, target.position);
            animator.SetIKRotation(goal, target.rotation);
        }
    }
}
