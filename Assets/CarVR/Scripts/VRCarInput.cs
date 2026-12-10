using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;
using System.Globalization;
using Ezereal;

namespace CarVR
{
    /// <summary>
    /// Conduite VR pour le camion Ezereal (Quest 2) :
    /// - gâchette droite = accélérer, gâchette gauche = freiner
    /// - bouton latéral (grip) près du volant = attraper le volant, puis tourner les mains pour braquer
    /// - A = rétrograder (N puis R), B = monter (N puis D)
    /// Le clavier (ZQSD / flèches) continue de marcher en même temps.
    /// </summary>
    public class VRCarInput : MonoBehaviour
    {
        [Header("Références")]
        public EzerealCarController car;
        public Transform leftHand;   // XR Origin > Camera Offset > Left Controller
        public Transform rightHand;  // XR Origin > Camera Offset > Right Controller

        public enum AxeDuVolant { X, Y, Z }

        [Header("Zone de prise du volant (anneau autour de la jante)")]
        [Tooltip("Axe de rotation du volant dans son repère local. BMW et camion Ezereal : Z.")]
        public AxeDuVolant axeDuVolant = AxeDuVolant.Z;
        [Tooltip("Distance le long de l'axe du volant (valeur « axe » du panneau), minimum en m. Négatif = côté conducteur ou côté opposé selon le volant.")]
        [SerializeField] float distanceAxeMin = -0.05f;
        [Tooltip("Distance le long de l'axe du volant (valeur « axe » du panneau), maximum en m.")]
        [SerializeField] float distanceAxeMax = 0.05f;
        [Tooltip("Distance entre le centre et la main ramenée dans le plan du volant (valeur « centre » du panneau), minimum en m.")]
        [SerializeField] float distanceCentreMin = 0.20f;
        [Tooltip("Distance entre le centre et la main ramenée dans le plan du volant (valeur « centre » du panneau), maximum en m.")]
        [SerializeField] float distanceCentreMax = 0.23f;
        [Tooltip("Marge (m) ajoutée à la zone pour lâcher : la main lâche le volant quand elle sort de la zone + cette marge. Évite que la prise saute à cause du tremblement du suivi.")]
        public float margeLacher = 0.03f;

        [Header("Indicateurs (visibles en jeu)")]
        [Tooltip("Petite sphère sur chaque manette : rouge = hors zone, vert = sur la jante (le grip attrape), bleu = tient le volant.")]
        public bool afficherIndicateurs = true;
        public float tailleIndicateur = 0.03f;
        public Color couleurHorsZone = new Color(0.89f, 0.29f, 0.29f);
        public Color couleurDansZone = new Color(0.39f, 0.6f, 0.13f);
        public Color couleurTientVolant = new Color(0.22f, 0.54f, 0.87f);

        [Header("Panneau des distances (temps réel)")]
        [Tooltip("Affiche devant la caméra, pour chaque main, la distance le long de l'axe et la distance au centre dans le plan du volant.")]
        public bool afficherPanneauDistances = true;
        [Tooltip("Position du panneau par rapport à la caméra (m) : x = droite, y = haut, z = devant.")]
        public Vector3 positionPanneau = new Vector3(0f, 0.12f, 0.45f);

        [Header("Volant")]
        [Tooltip("Pression du bouton latéral à partir de laquelle on tient le volant (0..1).")]
        [Range(0.1f, 1f)] public float gripThreshold = 0.5f;

        [Header("Vitesses (boutons A / B de la manette droite)")]
        public bool gearButtons = true;

        [Header("Debug")]
        [SerializeField] float throttle;
        [SerializeField] float brake;
        [SerializeField] bool leftHolding;
        [SerializeField] bool rightHolding;
        [SerializeField] float wheelRotation; // degrés autour de l'axe du volant (Z local), limité à ± MaxSteeringWheelRotation (450°)

        InputAction rightTrigger, leftTrigger, leftGrip, rightGrip, buttonA, buttonB;
        Vector3 leftPrevDir, rightPrevDir;
        bool wasHolding;

        void Awake()
        {
            if (car == null) car = GetComponentInChildren<EzerealCarController>();

            rightTrigger = new InputAction("VR Accelerate", InputActionType.Value, "<XRController>{RightHand}/trigger");
            leftTrigger  = new InputAction("VR Brake",      InputActionType.Value, "<XRController>{LeftHand}/trigger");
            leftGrip     = new InputAction("VR Left Grip",  InputActionType.Value, "<XRController>{LeftHand}/grip");
            rightGrip    = new InputAction("VR Right Grip", InputActionType.Value, "<XRController>{RightHand}/grip");
            buttonA      = new InputAction("VR Down Shift", InputActionType.Button, "<XRController>{RightHand}/primaryButton");
            buttonB      = new InputAction("VR Up Shift",   InputActionType.Button, "<XRController>{RightHand}/secondaryButton");
        }

        void Start()
        {
            indicateurGauche = CreerIndicateur(leftHand, "Indicateur prise gauche");
            indicateurDroit = CreerIndicateur(rightHand, "Indicateur prise droite");
            CreerPanneau();
        }

        void LateUpdate()
        {
            MettreAJourIndicateur(indicateurGauche, leftHand, leftHolding);
            MettreAJourIndicateur(indicateurDroit, rightHand, rightHolding);
            MettreAJourPanneau();
        }

        void OnEnable()
        {
            rightTrigger.Enable(); leftTrigger.Enable();
            leftGrip.Enable(); rightGrip.Enable();
            buttonA.Enable(); buttonB.Enable();
        }

        void OnDisable()
        {
            rightTrigger.Disable(); leftTrigger.Disable();
            leftGrip.Disable(); rightGrip.Disable();
            buttonA.Disable(); buttonB.Disable();

            if (car != null)
            {
                car.SetVRPedals(0f, 0f);
                car.SetVRSteering(false, 0f);
            }
            leftHolding = rightHolding = wasHolding = false;
        }

        void OnDestroy()
        {
            rightTrigger?.Dispose(); leftTrigger?.Dispose();
            leftGrip?.Dispose(); rightGrip?.Dispose();
            buttonA?.Dispose(); buttonB?.Dispose();
        }

        void Update()
        {
            if (car == null) return;

            // --- Pédales (gâchettes) ---
            throttle = rightTrigger.ReadValue<float>();
            brake = leftTrigger.ReadValue<float>();
            car.SetVRPedals(throttle, brake);

            // --- Boîte auto ---
            if (gearButtons)
            {
                if (buttonA.WasPressedThisFrame()) car.ShiftDown();
                if (buttonB.WasPressedThisFrame()) car.ShiftUp();
            }

            // --- Volant ---
            Transform wheel = car.SteeringWheel;
            if (wheel == null) return;

            Vector3 center = wheel.position;
            Vector3 axis = wheel.forward; // le volant tourne autour de son axe Z local

            float delta = 0f;
            int hands = 0;
            UpdateHand(leftHand, leftGrip, center, axis, ref leftHolding, ref leftPrevDir, ref delta, ref hands);
            UpdateHand(rightHand, rightGrip, center, axis, ref rightHolding, ref rightPrevDir, ref delta, ref hands);

            bool holding = leftHolding || rightHolding;
            float maxRot = Mathf.Max(1f, car.MaxSteeringWheelRotation);

            if (holding && !wasHolding)
            {
                // On reprend le volant là où il est (il a pu revenir vers le centre)
                wheelRotation = car.GetSteeringWheelRotationFromWheels();
            }

            if (holding)
            {
                if (hands > 0) wheelRotation += delta / hands; // moyenne des deux mains
                wheelRotation = Mathf.Clamp(wheelRotation, -maxRot, maxRot);

                // Le volant tourne par-dessus son orientation d'origine (+ mains du conducteur via l'Animator du volant)
                car.ApplySteeringWheelRotation(wheelRotation);

                // Le sens "droite" dépend de l'orientation du volant : c'est le contrôleur qui le connaît
                car.SetVRSteering(true, wheelRotation * car.SteeringWheelZSignForRight / maxRot);
            }
            else
            {
                car.SetVRSteering(false, 0f); // relâché : le volant revient au centre, le clavier reprend la main
            }

            wasHolding = holding;
        }

        void UpdateHand(Transform hand, InputAction grip, Vector3 center, Vector3 axis,
                        ref bool holding, ref Vector3 prevDir, ref float delta, ref int hands)
        {
            if (hand == null) { holding = false; return; }

            bool gripPressed = grip.ReadValue<float>() >= gripThreshold;
            Vector3 dir = Vector3.ProjectOnPlane(hand.position - center, axis);

            if (!holding)
            {
                // On attrape seulement si la main est près du volant au moment où on appuie
                if (gripPressed && TientLeVolant(car.SteeringWheel, hand.position) && dir.sqrMagnitude > 0.0004f)
                {
                    holding = true;
                    prevDir = dir;
                }
                return;
            }

            // On lâche si on relâche le grip OU si la main sort de la zone (+ marge) : le volant revient alors au centre
            if (!gripPressed || !TientLeVolant(car.SteeringWheel, hand.position, margeLacher))
            {
                holding = false;
                return;
            }

            if (dir.sqrMagnitude > 0.0004f) // main pas pile au centre (2 cm)
            {
                delta += Vector3.SignedAngle(prevDir, dir, axis);
                hands++;
                prevDir = dir;
            }
        }

        // ---- Zone de prise : anneau plat autour de la jante -------------------------------

        /// <summary>
        /// Vrai si la manette est sur la jante : près du plan du volant (test 1)
        /// et, une fois ramenée dans ce plan, entre distanceCentreMin et distanceCentreMax du centre (test 2).
        /// </summary>
        bool TientLeVolant(Transform volant, Vector3 positionManette, float marge = 0f)
        {
            if (volant == null) return false;
            Vector3 positionLocale = volant.InverseTransformPoint(positionManette); // main vue depuis le volant
            DecouperSelonAxe(positionLocale, out float distanceAuPlan, out Vector2 pointDansLePlan);

            // Test 1 : la main est près du plan du volant
            if (distanceAuPlan < distanceAxeMin - marge || distanceAuPlan > distanceAxeMax + marge) return false;

            // Test 2 : main ramenée dans le plan, distance au centre entre distanceCentreMin et distanceCentreMax
            float distanceAuCentre = pointDansLePlan.magnitude;
            return distanceAuCentre >= distanceCentreMin - marge && distanceAuCentre <= distanceCentreMax + marge;
        }

        // ---- Panneau des distances en temps réel ----------------------------------------------

        TextMeshProUGUI textePanneau;
        GameObject objetPanneau;

        void CreerPanneau()
        {
            Camera cameraJoueur = Camera.main;
            if (cameraJoueur == null && leftHand != null) cameraJoueur = leftHand.root.GetComponentInChildren<Camera>();
            if (cameraJoueur == null)
            {
                Debug.LogWarning("[Car VR] Pas de caméra trouvée pour le panneau des distances.");
                return;
            }

            // Canvas en "World Space" accroché à la caméra : visible dans la vue Game ET dans le casque
            objetPanneau = new GameObject("Panneau distances volant", typeof(RectTransform), typeof(Canvas));
            objetPanneau.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var rectPanneau = (RectTransform)objetPanneau.transform;
            rectPanneau.SetParent(cameraJoueur.transform, false);
            rectPanneau.localPosition = positionPanneau;
            rectPanneau.localRotation = Quaternion.identity;
            rectPanneau.sizeDelta = new Vector2(1000f, 330f);
            rectPanneau.localScale = Vector3.one * 0.0004f; // 1000 px = 40 cm

            var fond = new GameObject("Fond", typeof(RectTransform), typeof(Image));
            Etirer((RectTransform)fond.transform, rectPanneau, 0f);
            fond.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.65f);

            var objetTexte = new GameObject("Texte", typeof(RectTransform), typeof(TextMeshProUGUI));
            Etirer((RectTransform)objetTexte.transform, rectPanneau, 20f);
            textePanneau = objetTexte.GetComponent<TextMeshProUGUI>();
            textePanneau.fontSize = 30f;
            textePanneau.color = Color.white;
            textePanneau.richText = true;
            textePanneau.alignment = TextAlignmentOptions.TopLeft;
            textePanneau.textWrappingMode = TextWrappingModes.NoWrap;
        }

        static void Etirer(RectTransform enfant, RectTransform parent, float marge)
        {
            enfant.SetParent(parent, false);
            enfant.anchorMin = Vector2.zero;
            enfant.anchorMax = Vector2.one;
            enfant.offsetMin = new Vector2(marge, marge);
            enfant.offsetMax = new Vector2(-marge, -marge);
        }

        void MettreAJourPanneau()
        {
            if (objetPanneau == null) return;
            objetPanneau.SetActive(afficherPanneauDistances);
            if (!afficherPanneauDistances || textePanneau == null) return;

            Transform volant = car != null ? car.SteeringWheel : null;
            if (volant == null) { textePanneau.text = "Volant introuvable"; return; }

            textePanneau.text =
                LigneMain("Main gauche", leftHand, leftHolding, volant) + "\n" +
                LigneMain("Main droite", rightHand, rightHolding, volant);
        }

        string LigneMain(string nom, Transform main, bool tient, Transform volant)
        {
            if (main == null) return "<b>" + nom + "</b> : manette non assignée";

            DecouperSelonAxe(volant.InverseTransformPoint(main.position), out float distanceAxe, out Vector2 pointDansLePlan);
            float distanceCentre = pointDansLePlan.magnitude;
            bool axeOk = distanceAxe >= distanceAxeMin && distanceAxe <= distanceAxeMax;
            bool centreOk = distanceCentre >= distanceCentreMin && distanceCentre <= distanceCentreMax;

            string etat = tient ? "<color=#5AA9FF>TIENT LE VOLANT</color>"
                        : (axeOk && centreOk ? "<color=#7BD34A>DANS LA ZONE</color>" : "<color=#FF6B6B>HORS ZONE</color>");

            return "<b>" + nom + "</b>   " + etat + "\n" +
                   "   axe " + axeDuVolant + " : " + Valeur(distanceAxe, axeOk) +
                   "   [" + Metres(distanceAxeMin) + " ; " + Metres(distanceAxeMax) + "]\n" +
                   "   centre (plan) : " + Valeur(distanceCentre, centreOk) +
                   "   [" + Metres(distanceCentreMin) + " ; " + Metres(distanceCentreMax) + "]";
        }

        static string Metres(float valeur) => valeur.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture) + " m";

        static string Valeur(float valeur, bool ok) =>
            (ok ? "<color=#7BD34A>" : "<color=#FF6B6B>") + Metres(valeur) + "</color>";

        // ---- Indicateurs de couleur sur les manettes (visibles dans la vue Game et dans le casque) ----

        Renderer indicateurGauche, indicateurDroit;

        Renderer CreerIndicateur(Transform manette, string nom)
        {
            if (manette == null) return null;
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = nom;
            Destroy(sphere.GetComponent<Collider>()); // purement visuel
            sphere.transform.SetParent(manette, false);
            sphere.transform.localScale = Vector3.one * tailleIndicateur;

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            var rendu = sphere.GetComponent<Renderer>();
            if (shader != null) rendu.material = new Material(shader);
            rendu.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return rendu;
        }

        void MettreAJourIndicateur(Renderer indicateur, Transform manette, bool tient)
        {
            if (indicateur == null) return;
            indicateur.enabled = afficherIndicateurs;
            if (!afficherIndicateurs) return;

            bool dansZone = car != null && TientLeVolant(car.SteeringWheel, manette.position);
            Color couleur = tient ? couleurTientVolant : (dansZone ? couleurDansZone : couleurHorsZone);
            Material materiau = indicateur.material;
            if (materiau.HasProperty("_BaseColor")) materiau.SetColor("_BaseColor", couleur); // URP
            else materiau.color = couleur;
        }

        /// <summary>Sépare une position locale en : distance le long de l'axe du volant + point dans le plan du volant.</summary>
        void DecouperSelonAxe(Vector3 p, out float distanceAuPlan, out Vector2 pointDansLePlan)
        {
            switch (axeDuVolant)
            {
                case AxeDuVolant.X: distanceAuPlan = p.x; pointDansLePlan = new Vector2(p.y, p.z); break;
                case AxeDuVolant.Y: distanceAuPlan = p.y; pointDansLePlan = new Vector2(p.x, p.z); break;
                default:            distanceAuPlan = p.z; pointDansLePlan = new Vector2(p.x, p.y); break;
            }
        }

        /// <summary>Remet un point du repère "axe + plan" dans le repère local du volant (pour le dessin).</summary>
        Vector3 PointLocal(float distanceAuPlan, float a, float b)
        {
            switch (axeDuVolant)
            {
                case AxeDuVolant.X: return new Vector3(distanceAuPlan, a, b);
                case AxeDuVolant.Y: return new Vector3(a, distanceAuPlan, b);
                default:            return new Vector3(a, b, distanceAuPlan);
            }
        }

        // Dessine la zone de prise dans la vue Scene (BMW sélectionnée) : 4 cercles + 8 traits
        void OnDrawGizmosSelected()
        {
            EzerealCarController voiture = car != null ? car : GetComponentInChildren<EzerealCarController>();
            if (voiture == null || voiture.SteeringWheel == null) return;

            Gizmos.matrix = voiture.SteeringWheel.localToWorldMatrix; // dessin dans le repère du volant
            Gizmos.color = new Color(0.11f, 0.62f, 0.46f);
            const int segments = 64;
            foreach (float rayon in new[] { distanceCentreMin, distanceCentreMax })
                foreach (float plan in new[] { distanceAxeMin, distanceAxeMax })
                    DessinerCercle(plan, rayon, segments);

            for (int i = 0; i < 8; i++) // traits qui relient les cercles pour voir l'épaisseur
            {
                float angle = i * Mathf.PI / 4f;
                float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
                Gizmos.DrawLine(PointLocal(distanceAxeMin, c * distanceCentreMin, s * distanceCentreMin), PointLocal(distanceAxeMax, c * distanceCentreMin, s * distanceCentreMin));
                Gizmos.DrawLine(PointLocal(distanceAxeMin, c * distanceCentreMax, s * distanceCentreMax), PointLocal(distanceAxeMax, c * distanceCentreMax, s * distanceCentreMax));
                Gizmos.DrawLine(PointLocal(distanceAxeMin, c * distanceCentreMin, s * distanceCentreMin), PointLocal(distanceAxeMin, c * distanceCentreMax, s * distanceCentreMax));
                Gizmos.DrawLine(PointLocal(distanceAxeMax, c * distanceCentreMin, s * distanceCentreMin), PointLocal(distanceAxeMax, c * distanceCentreMax, s * distanceCentreMax));
            }

            // En Play : chaque manette en vert si elle est sur la jante, en rouge sinon
            Gizmos.matrix = Matrix4x4.identity;
            foreach (Transform manette in new[] { leftHand, rightHand })
            {
                if (manette == null) continue;
                Gizmos.color = TientLeVolant(voiture.SteeringWheel, manette.position) ? Color.green : Color.red;
                Gizmos.DrawSphere(manette.position, 0.015f);
            }
        }

        void DessinerCercle(float distanceAuPlan, float rayon, int segments)
        {
            Vector3 precedent = PointLocal(distanceAuPlan, rayon, 0f);
            for (int i = 1; i <= segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                Vector3 point = PointLocal(distanceAuPlan, Mathf.Cos(angle) * rayon, Mathf.Sin(angle) * rayon);
                Gizmos.DrawLine(precedent, point);
                precedent = point;
            }
        }
    }
}
