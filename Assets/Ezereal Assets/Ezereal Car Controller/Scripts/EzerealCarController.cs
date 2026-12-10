using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;
using UnityEngine.UI;

namespace Ezereal
{
    public class EzerealCarController : MonoBehaviour // This is the main system resposible for car control.
    {
        [Header("Ezereal References")]

        [SerializeField] EzerealLightController ezerealLightController;
        [SerializeField] EzerealSoundController ezerealSoundController;
        [SerializeField] EzerealWheelFrictionController ezerealWheelFrictionController;

        [Header("References")]

        public Rigidbody vehicleRB;
        public WheelCollider frontLeftWheelCollider;
        public WheelCollider frontRightWheelCollider;
        public WheelCollider rearLeftWheelCollider;
        public WheelCollider rearRightWheelCollider;
        WheelCollider[] wheels;

        [SerializeField] Transform frontLeftWheelMesh;
        [SerializeField] Transform frontRightWheelMesh;
        [SerializeField] Transform rearLeftWheelMesh;
        [SerializeField] Transform rearRightWheelMesh;

        [SerializeField] Transform steeringWheel;

        [SerializeField] TMP_Text currentGearTMP_UI;
        [SerializeField] TMP_Text currentGearTMP_Dashboard;

        [SerializeField] TMP_Text currentSpeedTMP_UI;
        [SerializeField] TMP_Text currentSpeedTMP_Dashboard;
        [SerializeField] Slider accelerationSlider;

        [Header("Settings")]
        public bool isStarted = true;

        public float maxForwardSpeed = 100f; // 100f default
        public float maxReverseSpeed = 30f; // 30f default
        public float horsePower = 1000f; // 100f0 default
        public float brakePower = 2000f; // 2000f default
        public float handbrakeForce = 3000f; // 3000f default
        public float maxSteerAngle = 30f; // 30f default
        public float steeringSpeed = 5f; // 0.5f default
        public float stopThreshold = 1f; // 1f default. At what speed car will make a full stop
        public float decelerationSpeed = 0.5f; // 0.5f default
        public float maxSteeringWheelRotation = 450f; // Car VR : ±450° (1,25 tour de chaque côté). 360 for real steering wheel. 120 would be more suitable for racing.

        [Header("Drive Type")]
        public DriveTypes driveType = DriveTypes.RWD;

        [Header("Gearbox")]
        public AutomaticGears currentGear = AutomaticGears.Drive;

        [Header("Debug Info")]
        public bool stationary = true;
        [SerializeField] float currentSpeed = 0f;
        [SerializeField] float currentAccelerationValue = 0f;
        [SerializeField] float currentBrakeValue = 0f;
        [SerializeField] float currentHandbrakeValue = 0f;
        [SerializeField] float currentSteerAngle = 0f;
        [SerializeField] float targetSteerAngle = 0f;
        [SerializeField] float FrontLeftWheelRPM = 0f;
        [SerializeField] float FrontRightWheelRPM = 0f;
        [SerializeField] float RearLeftWheelRPM = 0f;
        [SerializeField] float RearRightWheelRPM = 0f;

        [SerializeField] float speedFactor = 0f; // Leave at zero. Responsible for smooth acceleration and near-top-speed slowdown.

        // ---- Car VR : entrées VR (ajout) -----------------------------------------------
        // Le clavier (ZQSD / fleches) continue de marcher : on combine clavier + VR.
        [Header("Car VR (entrées VR)")]
        [Tooltip("En VR, l'angle des roues suit directement le volant (sans lissage ni réduction avec la vitesse).")]
        public bool vrDirectSteering = true;
        [SerializeField] float keyboardAccelerationValue = 0f;
        [SerializeField] float keyboardBrakeValue = 0f;
        [SerializeField] float keyboardSteerValue = 0f;
        [SerializeField] float vrAccelerationValue = 0f;
        [SerializeField] float vrBrakeValue = 0f;
        [SerializeField] float vrSteerValue = 0f;
        [SerializeField] bool vrSteeringActive = false;
        bool brakeLightsOn = false;

        [Header("Car VR (volant)")]
        [Tooltip("Animator optionnel du volant (BMW MVC) : il place les mains du conducteur. On lui envoie l'angle du volant.")]
        public Animator steeringWheelAnimator;
        [Tooltip("Paramètre float de l'Animator du volant (degrés, -180..180).")]
        public string steeringWheelAnimatorParameter = "Angle";
        [Tooltip("1 = angle positif de l'Animator quand on tourne à droite. Mettre -1 si les mains du conducteur partent du mauvais côté.")]
        public float steeringWheelAnimatorSign = 1f;

        Quaternion steeringWheelBaseRotation = Quaternion.identity;
        float steeringWheelZSignForRight = -1f; // signe de la rotation autour du Z local du volant quand on tourne à droite
        int steeringWheelAnimatorHash;
        bool hasSteeringWheelAnimatorParameter;

        public Transform SteeringWheel => steeringWheel;
        public float MaxSteeringWheelRotation => maxSteeringWheelRotation;
        public bool VRSteeringActive => vrSteeringActive;
        /// <summary>-1 ou 1 : signe de la rotation autour du Z local du volant qui correspond à "tourner à droite".</summary>
        public float SteeringWheelZSignForRight => steeringWheelZSignForRight;

        /// <summary>
        /// Tourne le volant de "localZDegrees" autour de son axe (Z local), par-dessus son orientation d'origine,
        /// et met à jour l'Animator du volant (position des mains du conducteur).
        /// </summary>
        public void ApplySteeringWheelRotation(float localZDegrees)
        {
            if (steeringWheel == null) return;
            steeringWheel.localRotation = steeringWheelBaseRotation * Quaternion.AngleAxis(localZDegrees, Vector3.forward);

            if (steeringWheelAnimator != null && hasSteeringWheelAnimatorParameter)
            {
                // L'Animator va de -180 à 180 (180 et -180 = même pose) : on replie l'angle pour aller jusqu'à ±450°
                float rightAngle = localZDegrees * steeringWheelZSignForRight;
                steeringWheelAnimator.SetFloat(steeringWheelAnimatorHash, Mathf.DeltaAngle(0f, rightAngle * steeringWheelAnimatorSign));
            }
        }

        void InitSteeringWheel()
        {
            if (steeringWheel == null) return;
            steeringWheelBaseRotation = steeringWheel.localRotation;

            // Volant dont l'axe Z pointe vers l'avant de la voiture : tourner à droite = rotation négative (convention Ezereal).
            // Axe Z vers le conducteur : c'est l'inverse.
            Transform body = vehicleRB != null ? vehicleRB.transform : transform;
            steeringWheelZSignForRight = Vector3.Dot(steeringWheel.forward, body.forward) >= 0f ? -1f : 1f;

            hasSteeringWheelAnimatorParameter = false;
            if (steeringWheelAnimator != null && !string.IsNullOrEmpty(steeringWheelAnimatorParameter))
            {
                steeringWheelAnimatorHash = Animator.StringToHash(steeringWheelAnimatorParameter);
                foreach (var p in steeringWheelAnimator.parameters)
                    if (p.nameHash == steeringWheelAnimatorHash && p.type == AnimatorControllerParameterType.Float)
                        hasSteeringWheelAnimatorParameter = true;
            }
        }

        /// <summary>Gâchettes VR (0..1). Combinées avec le clavier (on prend la plus forte).</summary>
        public void SetVRPedals(float acceleration, float brake)
        {
            vrAccelerationValue = Mathf.Clamp01(acceleration);
            vrBrakeValue = Mathf.Clamp01(brake);
        }

        /// <summary>Volant VR. active = au moins une main tient le volant. steer : -1 (gauche) .. 1 (droite).</summary>
        public void SetVRSteering(bool active, float steer)
        {
            vrSteeringActive = active;
            vrSteerValue = Mathf.Clamp(steer, -1f, 1f);
        }

        /// <summary>Rotation actuelle du volant (degrés autour de son Z local), déduite de l'angle des roues.</summary>
        public float GetSteeringWheelRotationFromWheels()
        {
            float normalized = Mathf.Clamp(currentSteerAngle, -maxSteerAngle, maxSteerAngle);
            float rightAngle = normalized / Mathf.Max(0.01f, maxSteerAngle) * maxSteeringWheelRotation;
            return rightAngle * steeringWheelZSignForRight;
        }

        public void ShiftUp() => OnUpShift();
        public void ShiftDown() => OnDownShift();

        [Header("Car VR : conduite")]
        [Tooltip("Ralentissement automatique quand aucune pédale n'est appuyée (remplace decelerationSpeed). 0 = la voiture roule en roue libre sans freiner.")]
        public float ralentissementAuto = 0f;
        [Tooltip("Frein (gâchette gauche / S) maintenu à l'arrêt = passe en marche arrière ; il sert alors d'accélérateur arrière. Accélérateur à l'arrêt = repasse en marche avant.")]
        public bool marcheArriereAvecFrein = true;
        [Tooltip("En dessous de cette vitesse (km/h), la voiture est considérée à l'arrêt pour changer de sens.")]
        public float vitesseArretKmh = 2f;
        [Tooltip("Temps (s) qu'il faut garder la pédale appuyée à l'arrêt avant de changer de sens.")]
        public float delaiChangementSens = 0.3f;
        float tempsAvantChangementSens;

        void CombineInputs()
        {
            currentAccelerationValue = Mathf.Max(keyboardAccelerationValue, vrAccelerationValue);
            currentBrakeValue = Mathf.Max(keyboardBrakeValue, vrBrakeValue);

            if (marcheArriereAvecFrein) GererMarcheArriereAvecFrein();

            bool shouldBrakeLightsBeOn = isStarted && currentBrakeValue > 0f;
            if (shouldBrakeLightsBeOn != brakeLightsOn && ezerealLightController != null)
            {
                if (shouldBrakeLightsBeOn) ezerealLightController.BrakeLightsOn();
                else ezerealLightController.BrakeLightsOff();
            }
            brakeLightsOn = shouldBrakeLightsBeOn;
        }

        /// <summary>
        /// Car VR : marche arrière sur la pédale de frein.
        /// En marche avant : frein = freiner ; à l'arrêt, frein maintenu = passe en R.
        /// En marche arrière : frein = reculer, accélérateur = freiner ; à l'arrêt, accélérateur maintenu = repasse en D.
        /// </summary>
        void GererMarcheArriereAvecFrein()
        {
            float pedaleAccelerateur = currentAccelerationValue;
            float pedaleFrein = currentBrakeValue;
            bool aLArret = Mathf.Abs(currentSpeed) < vitesseArretKmh;

            bool veutChangerDeSens =
                aLArret &&
                ((currentGear == AutomaticGears.Drive && pedaleFrein > 0.1f && pedaleAccelerateur < 0.05f) ||
                 (currentGear == AutomaticGears.Reverse && pedaleAccelerateur > 0.1f && pedaleFrein < 0.05f));

            if (veutChangerDeSens)
            {
                tempsAvantChangementSens += Time.fixedDeltaTime;
                if (tempsAvantChangementSens >= delaiChangementSens)
                {
                    if (currentGear == AutomaticGears.Drive) { OnDownShift(); OnDownShift(); } // D -> N -> R
                    else { OnUpShift(); OnUpShift(); }                                         // R -> N -> D
                    tempsAvantChangementSens = 0f;
                }
            }
            else
            {
                tempsAvantChangementSens = 0f;
            }

            if (currentGear == AutomaticGears.Reverse)
            {
                // En marche arrière, les deux pédales échangent leur rôle
                currentAccelerationValue = pedaleFrein;
                currentBrakeValue = pedaleAccelerateur;
            }
        }
        // ---------------------------------------------------------------------------------

        private void Awake()
        {
            wheels = new WheelCollider[]
            {
            frontLeftWheelCollider,
            frontRightWheelCollider,
            rearLeftWheelCollider,
            rearRightWheelCollider,
            };

            InitSteeringWheel(); // Car VR

            if (ezerealLightController == null)
            {
                Debug.LogWarning("EzerealLightController reference is missing. Ignore or attach one if you want to have light controls.");
            }

            if (ezerealSoundController == null)
            {
                Debug.LogWarning("EzerealSoundController reference is missing. Ignore or attach one if you want to have engine sounds.");
            }

            if (ezerealWheelFrictionController == null)
            {
                Debug.LogWarning("EzerealWheelFrictionController reference is missing. Ignore or attach one if you want to have friction controls.");
            }

            if (vehicleRB == null)
            {
                Debug.LogError("VehicleRB reference is missing for EzerealCarController!");
            }

            if (isStarted)
            {
                Debug.Log("Car is started.");

                if (ezerealLightController != null)
                {
                    ezerealLightController.MiscLightsOn();
                }

                if (ezerealSoundController != null)
                {
                    ezerealSoundController.TurnOnEngineSound();
                }
            }
        }

        void OnStartCar()
        {
            isStarted = !isStarted;

            if (isStarted)
            {
                Debug.Log("Car started.");

                if (ezerealLightController != null)
                {
                    ezerealLightController.MiscLightsOn();
                }

                if (ezerealSoundController != null)
                {
                    ezerealSoundController.TurnOnEngineSound();
                }

            }
            else if (!isStarted)
            {
                Debug.Log("Car turned off");

                if (ezerealLightController != null)
                {
                    ezerealLightController.AllLightsOff();
                }

                if (ezerealSoundController != null)
                {
                    ezerealSoundController.TurnOffEngineSound();
                }

                frontLeftWheelCollider.motorTorque = 0;
                frontRightWheelCollider.motorTorque = 0;
                rearLeftWheelCollider.motorTorque = 0;
                rearRightWheelCollider.motorTorque = 0;
            }


        }

        void OnAccelerate(InputValue accelerationValue)
        {
            keyboardAccelerationValue = accelerationValue.Get<float>(); // Car VR : valeur clavier, combinée dans CombineInputs()
            //Debug.Log("Acceleration: " + currentAccelerationValue.ToString());
        }

        void Acceleration()
        {
            if (isStarted)
            {
                if (currentGear == AutomaticGears.Drive)
                {
                    // Calculate how close the car is to top speed
                    // as a number from zero to one
                    speedFactor = Mathf.InverseLerp(0, maxForwardSpeed, currentSpeed);

                    // Use that to calculate how much torque is available 
                    // (zero torque at top speed)
                    float currentMotorTorque = Mathf.Lerp(horsePower, 0, speedFactor);

                    if (currentAccelerationValue > 0f && currentSpeed < maxForwardSpeed)
                    {
                        if (driveType == DriveTypes.RWD)
                        {
                            rearLeftWheelCollider.motorTorque = currentMotorTorque * currentAccelerationValue;
                            rearRightWheelCollider.motorTorque = currentMotorTorque * currentAccelerationValue;
                        }
                        else if (driveType == DriveTypes.FWD)
                        {
                            frontLeftWheelCollider.motorTorque = currentMotorTorque * currentAccelerationValue;
                            frontRightWheelCollider.motorTorque = currentMotorTorque * currentAccelerationValue;
                        }
                        else if (driveType == DriveTypes.AWD)
                        {
                            frontLeftWheelCollider.motorTorque = currentMotorTorque * currentAccelerationValue;
                            frontRightWheelCollider.motorTorque = currentMotorTorque * currentAccelerationValue;
                            rearLeftWheelCollider.motorTorque = currentMotorTorque * currentAccelerationValue;
                            rearRightWheelCollider.motorTorque = currentMotorTorque * currentAccelerationValue;
                        }
                    }
                    else
                    {
                        frontLeftWheelCollider.motorTorque = 0;
                        frontRightWheelCollider.motorTorque = 0;
                        rearLeftWheelCollider.motorTorque = 0;
                        rearRightWheelCollider.motorTorque = 0;
                    }
                }

                if (currentGear == AutomaticGears.Reverse)
                {
                    if (currentAccelerationValue > 0f && currentSpeed > -maxReverseSpeed)
                    {
                        // Car VR : on garde la valeur de la gâchette (recul progressif) au lieu de forcer 1

                        if (driveType == DriveTypes.RWD)
                        {
                            rearLeftWheelCollider.motorTorque = -currentAccelerationValue * horsePower;
                            rearRightWheelCollider.motorTorque = -currentAccelerationValue * horsePower;
                        }
                        else if (driveType == DriveTypes.FWD)
                        {
                            frontLeftWheelCollider.motorTorque = -currentAccelerationValue * horsePower;
                            frontRightWheelCollider.motorTorque = -currentAccelerationValue * horsePower;
                        }
                        else if (driveType == DriveTypes.AWD)
                        {
                            frontLeftWheelCollider.motorTorque = -currentAccelerationValue * horsePower;
                            frontRightWheelCollider.motorTorque = -currentAccelerationValue * horsePower;
                            rearLeftWheelCollider.motorTorque = -currentAccelerationValue * horsePower;
                            rearRightWheelCollider.motorTorque = -currentAccelerationValue * horsePower;
                        }

                    }
                    else
                    {
                        frontLeftWheelCollider.motorTorque = 0;
                        frontRightWheelCollider.motorTorque = 0;
                        rearLeftWheelCollider.motorTorque = 0;
                        rearRightWheelCollider.motorTorque = 0;
                    }
                }

                UpdateAccelerationSlider();
            }
        }

        void OnBrake(InputValue brakeValue)
        {
            keyboardBrakeValue = brakeValue.Get<float>(); // Car VR : valeur clavier, combinée dans CombineInputs() (feux stop gérés là-bas)
        }

        void Braking()
        {
            if (currentBrakeValue > 0f)
            {
                frontLeftWheelCollider.brakeTorque = currentBrakeValue * brakePower;
                frontRightWheelCollider.brakeTorque = currentBrakeValue * brakePower;
            }
            else
            {
                frontLeftWheelCollider.brakeTorque = 0;
                frontRightWheelCollider.brakeTorque = 0;
            }
        }

        void OnHandbrake(InputValue handbrakeValue)
        {
            currentHandbrakeValue = handbrakeValue.Get<float>();

            if (isStarted)
            {
                if (currentHandbrakeValue > 0)
                {
                    if (ezerealWheelFrictionController != null)
                    {
                        ezerealWheelFrictionController.StartDrifting(currentHandbrakeValue);
                    }

                    if (ezerealLightController != null)
                    {
                        ezerealLightController.HandbrakeLightOn();
                    }
                }
                else
                {
                    if (ezerealWheelFrictionController != null)
                    {
                        ezerealWheelFrictionController.StopDrifting();
                    }

                    if (ezerealLightController != null)
                    {
                        ezerealLightController.HandbrakeLightOff();
                    }
                }
            }
        }

        void Handbraking()
        {
            if (currentHandbrakeValue > 0f)
            {
                rearLeftWheelCollider.motorTorque = 0;
                rearRightWheelCollider.motorTorque = 0;
                rearLeftWheelCollider.brakeTorque = currentHandbrakeValue * handbrakeForce;
                rearRightWheelCollider.brakeTorque = currentHandbrakeValue * handbrakeForce;


            }
            else
            {
                rearLeftWheelCollider.brakeTorque = 0;
                rearRightWheelCollider.brakeTorque = 0;
            }
        }

        void OnSteer(InputValue turnValue)
        {
            keyboardSteerValue = turnValue.Get<float>(); // Car VR : clavier, utilisé quand personne ne tient le volant VR
        }

        void Steering()
        {
            if (vrSteeringActive && vrDirectSteering)
            {
                // Car VR : les roues suivent directement le volant tenu par les mains
                targetSteerAngle = vrSteerValue * maxSteerAngle;
                currentSteerAngle = targetSteerAngle;
            }
            else
            {
                targetSteerAngle = (vrSteeringActive ? vrSteerValue : keyboardSteerValue) * maxSteerAngle;

                float adjustedspeedFactor = Mathf.InverseLerp(20, maxForwardSpeed, currentSpeed); //minimum speed affecting steerAngle is 20
                float adjustedTurnAngle = targetSteerAngle * (1 - adjustedspeedFactor); //based on current speed.
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, adjustedTurnAngle, Time.deltaTime * steeringSpeed);
            }

            frontLeftWheelCollider.steerAngle = currentSteerAngle;
            frontRightWheelCollider.steerAngle = currentSteerAngle;

            UpdateWheel(frontLeftWheelCollider, frontLeftWheelMesh);
            UpdateWheel(frontRightWheelCollider, frontRightWheelMesh);
            UpdateWheel(rearLeftWheelCollider, rearLeftWheelMesh);
            UpdateWheel(rearRightWheelCollider, rearRightWheelMesh);
        }

        void Slowdown()
        {
            if (vehicleRB != null)
            {
                // Car VR : ralentissementAuto remplace decelerationSpeed (0 = pas de freinage automatique)
                if (ralentissementAuto > 0f && currentAccelerationValue == 0 && currentBrakeValue == 0 && currentHandbrakeValue == 0)
                {
#if UNITY_6000_0_OR_NEWER
                    vehicleRB.linearVelocity = Vector3.Lerp(vehicleRB.linearVelocity, Vector3.zero, Time.deltaTime * ralentissementAuto);
#else
                    vehicleRB.velocity = Vector3.Lerp(vehicleRB.velocity, Vector3.zero, Time.deltaTime * ralentissementAuto);
#endif
                }
            }
        }

        void OnDownShift()
        {
            switch (currentGear)
            {
                case AutomaticGears.Reverse:
                    //Debug.Log("Reverse, can't go any lower");
                    break;

                case AutomaticGears.Neutral:
                    currentGear--;
                    UpdateGearText("R");
                    if (isStarted && ezerealLightController != null)
                    {
                        ezerealLightController.ReverseLightsOn();
                    }
                    break;

                case AutomaticGears.Drive:
                    currentGear--;
                    UpdateGearText("N");
                    break;
            }
        }

        void OnUpShift()
        {
            switch (currentGear)
            {
                case AutomaticGears.Reverse:
                    currentGear++;
                    UpdateGearText("N");

                    if (isStarted && ezerealLightController != null)
                    {
                        ezerealLightController.ReverseLightsOff();
                    }

                    break;
                case AutomaticGears.Neutral:
                    currentGear++;
                    UpdateGearText("D");
                    break;
                case AutomaticGears.Drive:
                    //Debug.Log("Drive, can't go any higher");
                    break;
            }
        }



        private void FixedUpdate()
        {
            CombineInputs(); // Car VR : clavier + manettes VR

            Acceleration();

            Braking();

            Handbraking();

            Steering();

            Slowdown();

            RotateSteeringWheel();

            if
                (
                    Mathf.Abs(frontLeftWheelCollider.rpm) < stopThreshold &&
                    Mathf.Abs(frontRightWheelCollider.rpm) < stopThreshold &&
                    Mathf.Abs(rearLeftWheelCollider.rpm) < stopThreshold &&
                    Mathf.Abs(rearRightWheelCollider.rpm) < stopThreshold
                )
            {
                stationary = true;
            }
            else
            {
                stationary = false;
            }

            if (vehicleRB != null) // Unity uses m/s as for default. So I convert from m/s to km/h. For mph use 2.23694f instead of 3.6f.
            {
#if UNITY_6000_0_OR_NEWER
                currentSpeed = Vector3.Dot(vehicleRB.gameObject.transform.forward, vehicleRB.linearVelocity);
                currentSpeed *= 3.6f;
                UpdateSpeedText(currentSpeed);
#else
                currentSpeed = Vector3.Dot(vehicleRB.gameObject.transform.forward, vehicleRB.velocity);
                currentSpeed *= 3.6f; 
                UpdateSpeedText(currentSpeed);
#endif

            }


            FrontLeftWheelRPM = frontLeftWheelCollider.rpm;
            FrontRightWheelRPM = frontRightWheelCollider.rpm;
            RearLeftWheelRPM = rearLeftWheelCollider.rpm;
            RearRightWheelRPM = rearRightWheelCollider.rpm;
        }

        private void UpdateWheel(WheelCollider col, Transform mesh)
        {
            if (col == null || mesh == null) return;
            col.GetWorldPose(out Vector3 position, out Quaternion rotation);
            mesh.SetPositionAndRotation(position, rotation);
        }


        void RotateSteeringWheel()
        {
            if (vrSteeringActive) return; // Car VR : c'est le script VR (les mains) qui fait tourner le volant
            if (steeringWheel == null) return;

            // Car VR : rotation par-dessus l'orientation d'origine du volant (marche aussi pour un volant pivoté, comme celui de la BMW)
            float normalizedSteerAngle = Mathf.Clamp(frontLeftWheelCollider.steerAngle, -maxSteerAngle, maxSteerAngle);
            float rightAngle = normalizedSteerAngle / Mathf.Max(0.01f, maxSteerAngle) * maxSteeringWheelRotation;
            ApplySteeringWheelRotation(rightAngle * steeringWheelZSignForRight);
        }

        void UpdateGearText(string gear)
        {
            if (currentGearTMP_UI != null) currentGearTMP_UI.text = gear;
            if (currentGearTMP_Dashboard != null) currentGearTMP_Dashboard.text = gear;
        }

        void UpdateSpeedText(float speed)
        {
            speed = Mathf.Abs(speed);

            if (currentSpeedTMP_UI != null) currentSpeedTMP_UI.text = speed.ToString("F0");
            if (currentSpeedTMP_Dashboard != null) currentSpeedTMP_Dashboard.text = speed.ToString("F0");
        }

        void UpdateAccelerationSlider()
        {
            if (accelerationSlider == null) return;
            if (currentGear == AutomaticGears.Drive || currentGear == AutomaticGears.Reverse)
            {
                accelerationSlider.value = Mathf.Lerp(accelerationSlider.value, currentAccelerationValue, Time.deltaTime * 15f);
            }
            else
            {
                accelerationSlider.value = 0;
            }
        }

        public bool InAir()
        {
            foreach (WheelCollider wheel in wheels)
            {
                if (wheel.GetGroundHit(out _))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
