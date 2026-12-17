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
    /// Deux systèmes de braquage au pavé numérique : 1 = Volant (grip + tourner les mains),
    /// 2 = Visée (angle entre le rayon avant de la manette et l'avant de la voiture, avec zone morte).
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

        public enum SystemeDeConduite { Volant = 1, Visee = 2 }
        public enum MainDeVisee { Droite, Gauche }

        [Header("Système de conduite (pavé num 1 / 2)")]
        [Tooltip("1 = Volant : attraper la jante (grip) et tourner les mains.\n2 = Visée : l'angle entre le rayon avant de la manette et l'avant de la voiture donne le braquage.")]
        [SerializeField] SystemeDeConduite systemeActif = SystemeDeConduite.Volant;

        [Header("Système 2 : visée avec la manette (grip = tenir, tourner autour de Y = braquer)")]
        [Tooltip("Manette qui braque. Serrer son grip prend le « tout droit » ; tourner la manette autour de l'axe vertical braque. Relâcher = roues qui reviennent au centre.")]
        [SerializeField] MainDeVisee mainDeVisee = MainDeVisee.Droite;
        [Tooltip("Zone morte (degrés) : on commence à braquer quand l'angle dépasse cette valeur.")]
        [SerializeField, Range(0f, 30f)] float zoneMorte = 5f;
        [Tooltip("Hystérésis : une fois sorti de la zone morte, on n'y revient qu'en dessous de cet angle (≤ zone morte). Évite le clignotement à la limite.")]
        [SerializeField, Range(0f, 30f)] float zoneMorteRetour = 3f;
        [Tooltip("Angle (degrés) de la manette qui donne le braquage maximal (volant à ± MaxSteeringWheelRotation).")]
        [SerializeField, Range(10f, 120f)] float angleBraquageMax = 45f;
        [Tooltip("Courbe : 1 = linéaire ; > 1 = petits angles plus doux (plus précis en ligne droite), grands angles inchangés.")]
        [SerializeField, Range(1f, 3f)] float exposantCourbe = 1.5f;
        [Tooltip("Vitesse maximale de rotation du volant (degrés de volant par seconde). Supprime les à-coups.")]
        [SerializeField, Min(10f)] float vitesseVolantMax = 900f;
        [Tooltip("Lissage du braquage : plus grand = plus réactif. 0 = pas de lissage.")]
        [SerializeField, Min(0f)] float lissage = 12f;
        [Tooltip("Inverse le sens si la voiture tourne du mauvais côté.")]
        [SerializeField] bool inverserSens = false;

        [Header("Système 2 : rayon")]
        [Tooltip("Affiche le rayon avant de la manette de visée.")]
        [SerializeField] bool afficherRayon = true;
        [SerializeField, Min(0.1f)] float longueurRayon = 1.5f;
        [Tooltip("Couleur du rayon quand le grip n'est pas serré (le volant ne tourne pas).")]
        [SerializeField] Color couleurRayonRepos = Color.white;
        [Tooltip("Couleur du rayon quand le grip est serré (on braque avec la manette).")]
        [SerializeField] Color couleurRayonVirage = new Color(1f, 0.6f, 0.1f);

        [Header("Debug système 2")]
        [SerializeField] bool gripViseeAppuye;   // grip de la manette de visée serré
        [SerializeField] float angleManette;     // rotation autour de Y depuis le zéro, en degrés (+ = droite)
        [SerializeField] float braquageVisee;    // -1..1 envoyé à la voiture

        Quaternion rotationZero;        // rotation locale de la manette au moment où le grip a été serré
        bool viseeEnCours;              // grip serré et zéro pris
        bool horsZoneMorte;             // état de l'hystérésis
        float braquageCibleLimite;      // braquage après limitation de vitesse (avant lissage)

        void OnValidate()
        {
            zoneMorteRetour = Mathf.Min(zoneMorteRetour, zoneMorte);
            angleBraquageMax = Mathf.Max(angleBraquageMax, zoneMorte + 1f);
        }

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
            CreerRayon();
        }

        void LateUpdate()
        {
            MettreAJourIndicateur(indicateurGauche, leftHand, leftHolding);
            MettreAJourIndicateur(indicateurDroit, rightHand, rightHolding);
            MettreAJourPanneau();
            MettreAJourRayon();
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
            ReinitialiserVisee();
        }

        void ReinitialiserVisee()
        {
            braquageVisee = braquageCibleLimite = angleManette = 0f;
            viseeEnCours = horsZoneMorte = gripViseeAppuye = false;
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

            // --- Choix du système (pavé numérique 1 / 2) ---
            LireChangementDeSysteme();

            if (systemeActif == SystemeDeConduite.Visee)
            {
                ConduireParVisee();
                return;
            }

            // --- Système 1 : volant ---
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

        // ---- Changement de système --------------------------------------------------------------

        void LireChangementDeSysteme()
        {
            Keyboard clavier = Keyboard.current;
            if (clavier == null) return;
            if (clavier.numpad1Key.wasPressedThisFrame) ChangerDeSysteme(SystemeDeConduite.Volant);
            else if (clavier.numpad2Key.wasPressedThisFrame) ChangerDeSysteme(SystemeDeConduite.Visee);
        }

        void ChangerDeSysteme(SystemeDeConduite nouveauSysteme)
        {
            if (nouveauSysteme == systemeActif) return;
            systemeActif = nouveauSysteme;

            // On repart propre : personne ne tient le volant, braquage à zéro
            leftHolding = rightHolding = wasHolding = false;
            ReinitialiserVisee();
            if (car != null) car.SetVRSteering(false, 0f);

            Debug.Log("[Car VR] Système de conduite : " + (int)systemeActif + " (" + systemeActif + ")");
        }

        // ---- Système 2 : visée avec le rayon avant de la manette --------------------------------

        Transform ManetteDeVisee() => mainDeVisee == MainDeVisee.Droite ? rightHand : leftHand;
        InputAction GripDeVisee() => mainDeVisee == MainDeVisee.Droite ? rightGrip : leftGrip;

        void ConduireParVisee()
        {
            leftHolding = rightHolding = wasHolding = false; // pas de prise de jante dans ce mode

            Transform manette = ManetteDeVisee();
            gripViseeAppuye = manette != null && GripDeVisee().ReadValue<float>() >= gripThreshold;

            float braquageCible = 0f;
            if (gripViseeAppuye)
            {
                // localRotation = donnée brute du suivi (par rapport au Camera Offset) : la voiture n'y entre pas
                if (!viseeEnCours)
                {
                    rotationZero = manette.localRotation; // le « tout droit » = la position au moment où on serre
                    viseeEnCours = true;
                    horsZoneMorte = false;
                }

                angleManette = AngleAutourDeY(manette.localRotation * Quaternion.Inverse(rotationZero));
                braquageCible = AngleVersBraquage(angleManette);
                if (inverserSens) braquageCible = -braquageCible;
            }
            else
            {
                viseeEnCours = false;
                horsZoneMorte = false;
                angleManette = 0f;
            }

            // Vitesse max du volant, puis lissage
            float maxRot = Mathf.Max(1f, car.MaxSteeringWheelRotation);
            float pasMax = vitesseVolantMax / maxRot * Time.deltaTime; // en braquage (-1..1) par frame
            braquageCibleLimite = Mathf.MoveTowards(braquageCibleLimite, braquageCible, pasMax);
            float facteurLissage = lissage > 0f ? 1f - Mathf.Exp(-lissage * Time.deltaTime) : 1f;
            braquageVisee = Mathf.Lerp(braquageVisee, braquageCibleLimite, facteurLissage);

            // Grip relâché et volant revenu au centre : on rend la main (clavier ZQSD, retour au centre Ezereal)
            if (!gripViseeAppuye && Mathf.Abs(braquageVisee) < 0.001f)
            {
                braquageVisee = braquageCibleLimite = 0f;
                car.SetVRSteering(false, 0f);
                return;
            }

            // Le volant suit visuellement le braquage
            wheelRotation = braquageVisee * maxRot * car.SteeringWheelZSignForRight;
            if (car.SteeringWheel != null) car.ApplySteeringWheelRotation(wheelRotation);
            car.SetVRSteering(true, braquageVisee);
        }

        /// <summary>
        /// Décomposition « swing-twist » : garde seulement la part de la rotation qui tourne autour de l'axe Y
        /// (vertical) et ignore l'inclinaison et le poignet. Contrairement au calcul avec le vecteur avant,
        /// ça reste fiable même si la manette est penchée vers le bas. Résultat en degrés, + = vers la droite.
        /// </summary>
        static float AngleAutourDeY(Quaternion rotation)
        {
            float y = rotation.y, w = rotation.w;
            if (w < 0f) { y = -y; w = -w; } // même rotation, on prend le plus court chemin
            if (y * y + w * w < 1e-8f) return 0f; // rotation de 180° pure autour d'un axe horizontal : indéfini
            return 2f * Mathf.Atan2(y, w) * Mathf.Rad2Deg; // entre -180 et 180
        }

        /// <summary>Angle (degrés) → braquage -1..1 : zone morte avec hystérésis, puis courbe jusqu'à angleBraquageMax.</summary>
        float AngleVersBraquage(float angle)
        {
            float ecart = Mathf.Abs(angle);
            if (!horsZoneMorte && ecart > zoneMorte) horsZoneMorte = true;
            else if (horsZoneMorte && ecart < zoneMorteRetour) horsZoneMorte = false;
            if (!horsZoneMorte) return 0f;

            float plage = Mathf.Max(0.1f, angleBraquageMax - zoneMorteRetour);
            float normalise = Mathf.Clamp01((ecart - zoneMorteRetour) / plage);
            return Mathf.Sign(angle) * Mathf.Pow(normalise, exposantCourbe);
        }

        LineRenderer rayonVisee;

        void CreerRayon()
        {
            var objetRayon = new GameObject("Rayon visée (système 2)");
            rayonVisee = objetRayon.AddComponent<LineRenderer>();
            rayonVisee.positionCount = 2;
            rayonVisee.useWorldSpace = true;
            rayonVisee.widthMultiplier = 0.005f;
            rayonVisee.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader != null) rayonVisee.material = new Material(shader);
            rayonVisee.enabled = false;
        }

        void MettreAJourRayon()
        {
            if (rayonVisee == null) return;
            Transform manette = ManetteDeVisee();
            bool visible = afficherRayon && systemeActif == SystemeDeConduite.Visee && manette != null;
            rayonVisee.enabled = visible;
            if (!visible) return;

            rayonVisee.SetPosition(0, manette.position);
            rayonVisee.SetPosition(1, manette.position + manette.forward * longueurRayon);

            Color couleur = gripViseeAppuye ? couleurRayonVirage : couleurRayonRepos;
            Material materiau = rayonVisee.material;
            if (materiau.HasProperty("_BaseColor")) materiau.SetColor("_BaseColor", couleur); // URP
            else materiau.color = couleur;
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
            rectPanneau.sizeDelta = new Vector2(1000f, 380f);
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

            if (systemeActif == SystemeDeConduite.Visee)
            {
                textePanneau.text =
                    "<b>Système 2</b> : visée manette " + mainDeVisee.ToString().ToLower() + "   (pavé num 1 = volant)\n" +
                    "   grip : " + (gripViseeAppuye ? "<color=#FFA040>SERRÉ (braque)</color>" : "<color=#FFFFFF>relâché</color>") + "\n" +
                    "   angle Y : " + Degres(angleManette) +
                    "   zone morte " + zoneMorte.ToString("0.#", CultureInfo.InvariantCulture) + "° / retour " + zoneMorteRetour.ToString("0.#", CultureInfo.InvariantCulture) + "°" +
                    "   max ±" + angleBraquageMax.ToString("0.#", CultureInfo.InvariantCulture) + "°\n" +
                    "   braquage : " + (braquageVisee * 100f).ToString("+0;-0;0", CultureInfo.InvariantCulture) + " %";
                return;
            }

            Transform volant = car != null ? car.SteeringWheel : null;
            if (volant == null) { textePanneau.text = "Volant introuvable"; return; }

            textePanneau.text =
                "<b>Système 1</b> : volant   (pavé num 2 = visée)\n" +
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

        static string Degres(float valeur) => valeur.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "°";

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
            bool visible = afficherIndicateurs && systemeActif == SystemeDeConduite.Volant; // inutiles en mode visée
            indicateur.enabled = visible;
            if (!visible) return;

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
