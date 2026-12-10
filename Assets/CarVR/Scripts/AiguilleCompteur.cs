using UnityEngine;
using Ezereal;

namespace CarVR
{
    /// <summary>
    /// Fait tourner une aiguille de compteur (petit cube long et fin) selon la vitesse de la voiture.
    /// À mettre sur le pivot de l'aiguille (BMW : "SpeedNeedle (1)", au centre du cadran).
    /// Angles par défaut = réglages d'origine de MVC pour la BMW M3 E46 : 52,314° à 0 km/h, -226,54° à 300 km/h, autour de Z.
    /// </summary>
    public class AiguilleCompteur : MonoBehaviour
    {
        public enum AxeRotation { X, Y, Z }

        [Header("Voiture")]
        public EzerealCarController voiture;

        [Header("Cadran")]
        [Tooltip("Axe local autour duquel l'aiguille tourne.")]
        public AxeRotation axeRotation = AxeRotation.Z;
        [Tooltip("Angle de l'aiguille (degrés) à 0 km/h.")]
        public float angleVitesseZero = 52.314f;
        [Tooltip("Angle de l'aiguille (degrés) à la vitesse max du cadran.")]
        public float angleVitesseMax = -226.54f;
        [Tooltip("Vitesse (km/h) écrite au bout du cadran.")]
        public float vitesseMaxCadran = 300f;
        [Tooltip("Angle de l'aiguille dans la scène (mode édition), pour retrouver sa position de repos. BMW : 52,314.")]
        public float angleDansLaScene = 52.314f;

        [Header("Mouvement")]
        [Tooltip("Vitesse de rattrapage de l'aiguille (plus grand = plus nerveux, 0 = instantané).")]
        public float lissage = 8f;

        [Header("Test")]
        [Tooltip("Coché : l'aiguille affiche « vitesseDeTest » au lieu de la vraie vitesse (pour vérifier l'alignement en Play).")]
        public bool utiliserVitesseDeTest = false;
        [Range(0f, 300f)] public float vitesseDeTest = 0f;

        [Header("Debug")]
        [SerializeField] float vitesseAffichee;

        Quaternion rotationDeBase; // rotation de l'aiguille sans l'angle de la vitesse
        Vector3 axeLocal;

        void Awake()
        {
            if (voiture == null) voiture = Object.FindFirstObjectByType<EzerealCarController>();
            axeLocal = axeRotation == AxeRotation.X ? Vector3.right : axeRotation == AxeRotation.Y ? Vector3.up : Vector3.forward;
            rotationDeBase = transform.localRotation * Quaternion.Inverse(Quaternion.AngleAxis(angleDansLaScene, axeLocal));
            AppliquerAngle(angleVitesseZero);
        }

        void LateUpdate()
        {
            float vitesseCible = utiliserVitesseDeTest ? vitesseDeTest : VitesseVoiture();
            vitesseAffichee = lissage > 0f
                ? Mathf.Lerp(vitesseAffichee, vitesseCible, 1f - Mathf.Exp(-lissage * Time.deltaTime))
                : vitesseCible;

            float t = Mathf.Clamp01(vitesseAffichee / Mathf.Max(1f, vitesseMaxCadran));
            AppliquerAngle(Mathf.Lerp(angleVitesseZero, angleVitesseMax, t));
        }

        /// <summary>Vitesse en km/h, calculée comme le compteur numérique d'Ezereal (marche arrière = valeur positive).</summary>
        float VitesseVoiture()
        {
            if (voiture == null || voiture.vehicleRB == null) return 0f;
            Rigidbody corps = voiture.vehicleRB;
            return Mathf.Abs(Vector3.Dot(corps.transform.forward, corps.linearVelocity)) * 3.6f;
        }

        void AppliquerAngle(float angle)
        {
            transform.localRotation = rotationDeBase * Quaternion.AngleAxis(angle, axeLocal);
        }
    }
}
