using UnityEngine;
using UnityEngine.InputSystem;
using Unity.XR.CoreUtils;

namespace CarVR
{
    /// <summary>
    /// À mettre sur le XR Origin (dans la voiture).
    /// - Au lancement, remet la vue dans l'axe de la voiture, à la place conducteur, quelle que soit
    ///   la direction du casque au démarrage (sinon la vue part sur le côté).
    /// - Bouton Y (manette gauche) ou touche C : recentrer à tout moment.
    /// - Coupe les autres caméras qui rendraient à la place de la caméra VR (ex. caméra recréée par MVC).
    /// </summary>
    [RequireComponent(typeof(XROrigin))]
    public class RecentrageVR : MonoBehaviour
    {
        [Header("Recentrage")]
        [Tooltip("Délai (s) après le lancement avant le premier recentrage (le temps que le suivi du casque démarre).")]
        public float delaiPremierRecentrage = 0.5f;
        [Tooltip("Remet aussi la tête à la position de départ du XR Origin (place conducteur). Décoché : seule la direction est corrigée.")]
        public bool recentrerPosition = true;

        [Header("Caméras")]
        [Tooltip("Désactive toute autre caméra qui rend à l'écran (Game view / casque) pendant le jeu.")]
        public bool desactiverAutresCameras = true;

        XROrigin origine;
        Vector3 positionDepart;
        Quaternion rotationDepart;
        InputAction actionRecentrer;
        float tempsAvantRecentrage;
        bool premierRecentrageFait;

        void Awake()
        {
            origine = GetComponent<XROrigin>();
            positionDepart = transform.localPosition;
            rotationDepart = transform.localRotation;

            actionRecentrer = new InputAction("Recentrer la vue VR", InputActionType.Button);
            actionRecentrer.AddBinding("<XRController>{LeftHand}/secondaryButton"); // bouton Y
            actionRecentrer.AddBinding("<Keyboard>/c");
        }

        void OnEnable()
        {
            actionRecentrer.Enable();
            tempsAvantRecentrage = delaiPremierRecentrage;
            premierRecentrageFait = false;
        }

        void OnDisable() => actionRecentrer.Disable();

        void Update()
        {
            if (!premierRecentrageFait)
            {
                tempsAvantRecentrage -= Time.unscaledDeltaTime;
                if (tempsAvantRecentrage <= 0f)
                {
                    Recentrer();
                    premierRecentrageFait = true;
                }
            }

            if (actionRecentrer.WasPressedThisFrame()) Recentrer();
        }

        void LateUpdate()
        {
            if (desactiverAutresCameras) DesactiverAutresCameras();
        }

        /// <summary>Tourne (et déplace) le XR Origin pour que le regard soit dans l'axe de la voiture, à la place conducteur.</summary>
        public void Recentrer()
        {
            if (origine == null || origine.Camera == null) return;
            Transform tete = origine.Camera.transform;

            // On repart de la pose d'origine du XR Origin dans la voiture
            transform.localPosition = positionDepart;
            transform.localRotation = rotationDepart;

            Vector3 haut = transform.up;
            Vector3 regardActuel = Vector3.ProjectOnPlane(tete.forward, haut);
            Vector3 regardVoulu = Vector3.ProjectOnPlane(transform.forward, haut); // = avant de la voiture
            if (regardActuel.sqrMagnitude < 0.0001f || regardVoulu.sqrMagnitude < 0.0001f) return;

            // 1. Direction : on tourne autour de la tête, seulement autour de l'axe vertical
            float ecart = Vector3.SignedAngle(regardActuel, regardVoulu, haut);
            transform.RotateAround(tete.position, haut, ecart);

            // 2. Position : la tête revient à la place conducteur (position de départ du XR Origin)
            if (recentrerPosition)
            {
                Vector3 placeConducteur = transform.parent != null ? transform.parent.TransformPoint(positionDepart) : positionDepart;
                transform.position += placeConducteur - tete.position;
            }
        }

        void DesactiverAutresCameras()
        {
            Camera cameraVR = origine != null ? origine.Camera : null;
            if (cameraVR == null) return;
            foreach (Camera autre in Camera.allCameras) // caméras actives uniquement
            {
                if (autre == cameraVR || autre.targetTexture != null) continue; // on garde les rendus dans une texture (rétros, écrans)
                autre.enabled = false;
                Debug.Log("[Car VR] Caméra « " + autre.name + " » désactivée : elle rendait à la place de la caméra VR.");
            }
        }
    }
}
