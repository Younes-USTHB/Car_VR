using UnityEngine;
using UnityEngine.InputSystem;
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

        [Header("Volant")]
        [Tooltip("Distance max (m) entre la manette et le centre du volant pour pouvoir l'attraper.")]
        public float grabRadius = 0.35f;
        [Tooltip("Pression du bouton latéral à partir de laquelle on tient le volant (0..1).")]
        [Range(0.1f, 1f)] public float gripThreshold = 0.5f;

        [Header("Vitesses (boutons A / B de la manette droite)")]
        public bool gearButtons = true;

        [Header("Debug")]
        [SerializeField] float throttle;
        [SerializeField] float brake;
        [SerializeField] bool leftHolding;
        [SerializeField] bool rightHolding;
        [SerializeField] float wheelRotation; // degrés autour de l'axe du volant

        InputAction rightTrigger, leftTrigger, leftGrip, rightGrip, buttonA, buttonB;
        Vector3 leftPrevDir, rightPrevDir;
        bool wasHolding;
        float wheelBaseX;

        void Awake()
        {
            if (car == null) car = GetComponentInChildren<EzerealCarController>();

            rightTrigger = new InputAction("VR Accelerate", InputActionType.Value, "<XRController>{RightHand}/trigger");
            leftTrigger  = new InputAction("VR Brake",      InputActionType.Value, "<XRController>{LeftHand}/trigger");
            leftGrip     = new InputAction("VR Left Grip",  InputActionType.Value, "<XRController>{LeftHand}/grip");
            rightGrip    = new InputAction("VR Right Grip", InputActionType.Value, "<XRController>{RightHand}/grip");
            buttonA      = new InputAction("VR Down Shift", InputActionType.Button, "<XRController>{RightHand}/primaryButton");
            buttonB      = new InputAction("VR Up Shift",   InputActionType.Button, "<XRController>{RightHand}/secondaryButton");

            if (car != null && car.SteeringWheel != null)
                wheelBaseX = car.SteeringWheel.localEulerAngles.x;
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

                wheel.localRotation = Quaternion.Euler(wheelBaseX, 0f, wheelRotation);

                // Rotation négative autour de Z = tourner à droite (même convention que Ezereal)
                car.SetVRSteering(true, -wheelRotation / maxRot);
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
                if (gripPressed && Vector3.Distance(hand.position, center) <= grabRadius && dir.sqrMagnitude > 0.0004f)
                {
                    holding = true;
                    prevDir = dir;
                }
                return;
            }

            if (!gripPressed)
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
    }
}
