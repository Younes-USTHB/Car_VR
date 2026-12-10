#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.XR.CoreUtils;
using Ezereal;

namespace CarVR.EditorTools
{
    /// <summary>
    /// Menu : Car VR > Créer la scène VR (camion Ezereal)
    /// Copie la scène de démo Ezereal dans Assets/Scenes/CarVR.unity (la démo d'origine n'est pas touchée),
    /// puis place le XR Origin dans le camion, au siège conducteur, et branche les manettes.
    /// </summary>
    public static class CarVRSetup
    {
        const string DemoScene = "Assets/Ezereal Assets/Ezereal Car Controller/Demo/URP/Ezereal Car Controller (URP Demo Scene).unity";
        const string TargetScene = "Assets/Scenes/CarVR.unity";
        const string XROriginPrefab = "Assets/Samples/XR Interaction Toolkit/3.5.1/Starter Assets/Prefabs/XR Origin (XR Rig).prefab";

        // Position des yeux par rapport au centre du volant (repère de la voiture)
        const float EyeBehindWheel = 0.40f;   // m vers l'arrière
        const float EyeAboveWheel = 0.22f;    // m vers le haut

        [MenuItem("Car VR/Créer la scène VR (camion Ezereal)")]
        public static void CreateScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            if (File.Exists(TargetScene))
            {
                if (!EditorUtility.DisplayDialog("Car VR", TargetScene + " existe déjà. La remplacer par une nouvelle copie de la démo ?", "Remplacer", "Annuler"))
                    return;
                AssetDatabase.DeleteAsset(TargetScene);
            }

            if (!AssetDatabase.CopyAsset(DemoScene, TargetScene))
            {
                EditorUtility.DisplayDialog("Car VR", "Impossible de copier la scène de démo :\n" + DemoScene, "OK");
                return;
            }

            EditorSceneManager.OpenScene(TargetScene);
            SetupOpenScene();
        }

        [MenuItem("Car VR/Installer le XR Origin dans la scène ouverte")]
        public static void SetupOpenScene()
        {
            var car = Object.FindFirstObjectByType<EzerealCarController>();
            if (car == null)
            {
                EditorUtility.DisplayDialog("Car VR", "Aucun EzerealCarController dans la scène ouverte.", "OK");
                return;
            }

            Transform carRoot = car.vehicleRB != null ? car.vehicleRB.transform : car.transform.root;

            XROrigin existing = carRoot.GetComponentInChildren<XROrigin>(true);
            if (existing != null)
            {
                // Déjà installé : on répare (autres XR Origin, simulateur, position derrière le volant)
                DisableOtherRigs(existing.gameObject);
                PlaceBehindWheel(existing.transform, car, carRoot);
                EditorSceneManager.MarkSceneDirty(carRoot.gameObject.scene);
                EditorSceneManager.SaveScene(carRoot.gameObject.scene);
                Selection.activeGameObject = existing.gameObject;
                Debug.Log("[Car VR] XR Origin du camion replacé derrière le volant, autres XR Origin désactivés.");
                return;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(XROriginPrefab);
            if (prefab == null)
            {
                EditorUtility.DisplayDialog("Car VR", "Prefab XR Origin introuvable :\n" + XROriginPrefab, "OK");
                return;
            }

            // 1. Physique plus fluide pour la VR (la caméra est enfant du Rigidbody)
            if (car.vehicleRB != null)
            {
                Undo.RecordObject(car.vehicleRB, "Car VR");
                car.vehicleRB.interpolation = RigidbodyInterpolation.Interpolate;
            }

            // 2. XR Origin au siège conducteur
            Transform cockpit = FindDeep(carRoot, "Cockpit Point");
            var xr = (GameObject)PrefabUtility.InstantiatePrefab(prefab, carRoot.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(xr, "Car VR");
            xr.transform.SetParent(carRoot, false);
            xr.transform.position = cockpit != null ? cockpit.position : carRoot.position + carRoot.up * 1.5f;
            xr.transform.rotation = carRoot.rotation;
            PlaceBehindWheel(xr.transform, car, carRoot); // yeux juste derrière le volant

            // Mode "Device" : la tête du joueur est placée au point conducteur (position assise)
            var origin = xr.GetComponent<XROrigin>();
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Device;
            origin.CameraYOffset = 0f;
            EditorUtility.SetDirty(origin);
            if (origin.GetComponent<CarVR.RecentrageVR>() == null)
                Undo.AddComponent<CarVR.RecentrageVR>(xr); // vue remise dans l'axe de la voiture au lancement

            // 3. Pas de déplacement à pied dans la voiture : on coupe la locomotion et les collisions du joueur
            Transform locomotion = FindDeep(xr.transform, "Locomotion");
            if (locomotion != null) locomotion.gameObject.SetActive(false);
            foreach (var cc in xr.GetComponentsInChildren<CharacterController>(true)) cc.enabled = false;
            foreach (var col in xr.GetComponentsInChildren<Collider>(true))
                if (!col.isTrigger) col.enabled = false;

            // 3b. Un seul joueur : on désactive les autres XR Origin (le simulateur reste actif)
            DisableOtherRigs(xr);

            // 4. Une seule caméra : on désactive les autres caméras principales de la démo
            Camera xrCam = xr.GetComponentInChildren<Camera>(true);
            foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (cam == xrCam || cam.transform.IsChildOf(xr.transform)) continue;
                if (cam.CompareTag("MainCamera"))
                {
                    Undo.RecordObject(cam.gameObject, "Car VR");
                    cam.gameObject.SetActive(false);
                    Debug.Log("[Car VR] Caméra désactivée (remplacée par la caméra VR) : " + cam.name);
                }
            }

            // 5. Script de conduite VR
            var input = carRoot.GetComponent<VRCarInput>();
            if (input == null) input = Undo.AddComponent<VRCarInput>(carRoot.gameObject);
            input.car = car;
            input.leftHand = FindDeep(xr.transform, "Left Controller");
            input.rightHand = FindDeep(xr.transform, "Right Controller");
            EditorUtility.SetDirty(input);

            EditorSceneManager.MarkSceneDirty(carRoot.gameObject.scene);
            EditorSceneManager.SaveScene(carRoot.gameObject.scene);
            Selection.activeGameObject = xr;

            Debug.Log("[Car VR] XR Origin installé dans « " + carRoot.name + " ». Gâchette droite = accélérer, gauche = freiner, grip = tenir le volant, A/B = vitesses. ZQSD marche toujours.");
        }

        [MenuItem("Car VR/Replacer la caméra derrière le volant")]
        public static void ReplaceCamera() => SetupOpenScene();

        // ------------------------------------------------------------------------------------------
        // BMW M3 E46 (MVC) sur la physique Ezereal
        // ------------------------------------------------------------------------------------------
        const string BMWPrefab = "Assets/BxB Studio/MVC Getting Started/Prefabs/Vehicles/Cars/2005 BMW M3 GTR E46.prefab";
        const string BMWScene = "Assets/Scenes/CarVR_BMW.unity";
        const float BMWSteeringWheelRotation = 450f; // ±450°
        static readonly string[] WheelNames = { "WheelFL", "WheelFR", "WheelRL", "WheelRR" };

        /// <summary>
        /// Copie la démo Ezereal dans Assets/Scenes/CarVR_BMW.unity, remplace la carrosserie du camion par la BMW de MVC
        /// (sans aucun script MVC), garde le conducteur et l'Animator du volant, branche le contrôleur Ezereal
        /// (ZQSD toujours actif via son PlayerInput) puis installe le XR Origin au volant.
        /// </summary>
        [MenuItem("Car VR/Créer la scène VR BMW")]
        public static void CreateBMWScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var bmwPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BMWPrefab);
            if (bmwPrefab == null)
            {
                EditorUtility.DisplayDialog("Car VR", "Prefab de la BMW introuvable :\n" + BMWPrefab, "OK");
                return;
            }

            if (File.Exists(BMWScene))
            {
                if (!EditorUtility.DisplayDialog("Car VR", BMWScene + " existe déjà. La remplacer par une nouvelle scène ?", "Remplacer", "Annuler"))
                    return;
                AssetDatabase.DeleteAsset(BMWScene);
            }

            if (!AssetDatabase.CopyAsset(DemoScene, BMWScene))
            {
                EditorUtility.DisplayDialog("Car VR", "Impossible de copier la scène de démo :\n" + DemoScene, "OK");
                return;
            }

            var scene = EditorSceneManager.OpenScene(BMWScene);

            var car = Object.FindFirstObjectByType<EzerealCarController>();
            if (car == null || car.vehicleRB == null || car.frontLeftWheelCollider == null)
            {
                EditorUtility.DisplayDialog("Car VR", "Le contrôleur Ezereal du camion est introuvable dans la démo.", "OK");
                return;
            }

            // 0. On "déprefabise" le camion pour pouvoir retirer sa carrosserie et garder son cerveau (PlayerInput + EzerealCarController)
            GameObject truckPrefabRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(car.gameObject);
            if (truckPrefabRoot != null)
                PrefabUtility.UnpackPrefabInstance(truckPrefabRoot, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            Transform truckBody = car.vehicleRB.transform;
            Vector3 spawnPos = truckBody.position + truckBody.up * 0.15f;
            Quaternion spawnRot = truckBody.rotation;
            WheelCollider wheelTemplate = car.frontLeftWheelCollider;

            // 1. La BMW, complètement détachée de son prefab
            var bmw = (GameObject)PrefabUtility.InstantiatePrefab(bmwPrefab, scene);
            PrefabUtility.UnpackPrefabInstance(bmw, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            bmw.name = "BMW M3 E46 (Ezereal VR)";
            bmw.transform.SetPositionAndRotation(spawnPos, spawnRot);
            SetLayerRecursively(bmw, 0); // calques MVC -> Default (évite les réglages de collisions MVC)

            // 2. On retire tout le code MVC (DLL) : la BMW ne garde que ses modèles, ses colliders et ses Animators
            int removed = StripMVCComponents(bmw);

            // 3. Rigidbody
            var rb = bmw.GetComponent<Rigidbody>();
            if (rb == null) rb = bmw.AddComponent<Rigidbody>();
            rb.isKinematic = false;
            rb.useGravity = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.linearDamping = 0f;
            rb.angularDamping = 0.05f;
            if (rb.mass < 500f) rb.mass = 1200f;
            rb.centerOfMass = new Vector3(0f, 0.35f, 0f); // centre de gravité bas : moins de tonneaux

            // 4. Roues : vrais WheelColliders Unity, réglés comme ceux du camion Ezereal
            Transform colliderRoot = bmw.transform.Find("WheelColliders");
            Transform meshRoot = bmw.transform.Find("WheelTransforms");
            var colliders = new WheelCollider[4];
            var meshes = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                Transform colT = colliderRoot != null ? FindDeep(colliderRoot, WheelNames[i]) : null;
                Transform meshT = meshRoot != null ? FindDeep(meshRoot, WheelNames[i]) : null;
                if (colT == null || meshT == null)
                {
                    EditorUtility.DisplayDialog("Car VR", "Roue " + WheelNames[i] + " introuvable dans la BMW.", "OK");
                    return;
                }

                var wc = colT.GetComponent<WheelCollider>();
                if (wc == null) wc = colT.gameObject.AddComponent<WheelCollider>();
                UnityEditorInternal.ComponentUtility.CopyComponent(wheelTemplate);
                UnityEditorInternal.ComponentUtility.PasteComponentValues(wc);
                wc.radius = WheelRadius(meshT, wheelTemplate.radius);
                colliders[i] = wc;

                // Pivot neutre : Ezereal impose la rotation du WheelCollider au mesh, le mesh garde ainsi son orientation d'origine
                var pivot = new GameObject(WheelNames[i] + " (Ezereal)").transform;
                pivot.SetParent(meshT.parent, false);
                pivot.SetPositionAndRotation(meshT.position, bmw.transform.rotation);
                meshT.SetParent(pivot, true);
                meshes[i] = pivot;
            }

            // 5. Volant + son Animator (gardé : il place les mains du conducteur)
            Transform steeringWheel = FindDeep(bmw.transform, "SteeringWheel");
            Animator wheelAnimator = steeringWheel != null ? steeringWheel.GetComponent<Animator>() : null;

            // 6. Conducteur gardé : IK maison à la place du script MVC
            Transform driver = bmw.transform.Find("Driver");
            Animator driverAnimator = driver != null ? driver.GetComponentInChildren<Animator>(true) : null;
            if (driverAnimator != null)
            {
                var ik = driverAnimator.GetComponent<CarVR.CarVRDriverIK>();
                if (ik == null) ik = driverAnimator.gameObject.AddComponent<CarVR.CarVRDriverIK>();
                if (steeringWheel != null)
                {
                    ik.leftHandTarget = FindDeep(steeringWheel, "LeftHandPivot");
                    ik.rightHandTarget = FindDeep(steeringWheel, "RightHandPivot");
                }
                ik.leftFootTarget = FindDeep(bmw.transform, "LeftFootPivot");
                ik.rightFootTarget = FindDeep(bmw.transform, "RightFootPivot");
                EditorUtility.SetDirty(ik);
            }

            // 7. Le cerveau Ezereal pilote maintenant la BMW
            var so = new SerializedObject(car);
            so.FindProperty("vehicleRB").objectReferenceValue = rb;
            so.FindProperty("frontLeftWheelCollider").objectReferenceValue = colliders[0];
            so.FindProperty("frontRightWheelCollider").objectReferenceValue = colliders[1];
            so.FindProperty("rearLeftWheelCollider").objectReferenceValue = colliders[2];
            so.FindProperty("rearRightWheelCollider").objectReferenceValue = colliders[3];
            so.FindProperty("frontLeftWheelMesh").objectReferenceValue = meshes[0];
            so.FindProperty("frontRightWheelMesh").objectReferenceValue = meshes[1];
            so.FindProperty("rearLeftWheelMesh").objectReferenceValue = meshes[2];
            so.FindProperty("rearRightWheelMesh").objectReferenceValue = meshes[3];
            so.FindProperty("steeringWheel").objectReferenceValue = steeringWheel;
            so.FindProperty("steeringWheelAnimator").objectReferenceValue = wheelAnimator;
            so.FindProperty("maxSteeringWheelRotation").floatValue = BMWSteeringWheelRotation;
            // Ces scripts pilotaient les phares / sons / adhérence du camion : ils n'ont plus de cible
            so.FindProperty("ezerealLightController").objectReferenceValue = null;
            so.FindProperty("ezerealSoundController").objectReferenceValue = null;
            so.FindProperty("ezerealWheelFrictionController").objectReferenceValue = null;
            so.FindProperty("currentGearTMP_Dashboard").objectReferenceValue = null;
            so.FindProperty("currentSpeedTMP_Dashboard").objectReferenceValue = null;
            so.ApplyModifiedPropertiesWithoutUndo();

            // PlayerInput envoie aussi ses messages (phares, etc.) aux composants désactivés : on les retire
            foreach (var c in Object.FindObjectsByType<EzerealLightController>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(c);
            foreach (var c in Object.FindObjectsByType<EzerealSoundController>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(c);
            foreach (var c in Object.FindObjectsByType<EzerealWheelFrictionController>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Object.DestroyImmediate(c);

            // 8. Le camion disparaît (son cerveau, son UI et les caméras de la démo restent)
            Object.DestroyImmediate(truckBody.gameObject);

            // 8 bis. Aiguille du compteur de vitesse animée (celle de MVC était figée sans son script)
            BrancherAiguilleCompteur(bmw.transform, car, false);

            // 9. XR Origin au volant (même menu que pour le camion)
            SetupOpenScene();

            Debug.Log("[Car VR] Scène BMW créée : " + BMWScene + " — " + removed + " composants MVC retirés, volant ±" + BMWSteeringWheelRotation +
                      "°, conducteur " + (driverAnimator != null ? "gardé (IK maison)" : "introuvable") +
                      ", Animator du volant " + (wheelAnimator != null ? "gardé" : "introuvable") + ".");
        }

        [MenuItem("Car VR/Ajouter le recentrage de la caméra VR")]
        public static void AjouterRecentrageVR()
        {
            var origine = Object.FindFirstObjectByType<XROrigin>();
            if (origine == null)
            {
                EditorUtility.DisplayDialog("Car VR", "Aucun XR Origin dans la scène ouverte.", "OK");
                return;
            }
            var recentrage = origine.GetComponent<CarVR.RecentrageVR>();
            if (recentrage == null) recentrage = Undo.AddComponent<CarVR.RecentrageVR>(origine.gameObject);
            EditorUtility.SetDirty(recentrage);
            EditorSceneManager.MarkSceneDirty(origine.gameObject.scene);
            Selection.activeGameObject = origine.gameObject;
            Debug.Log("[Car VR] Recentrage VR ajouté sur « " + origine.name + " » : vue remise dans l'axe au lancement, Y (manette gauche) ou C pour recentrer.");
            EditorUtility.DisplayDialog("Car VR", "Recentrage ajouté sur « " + origine.name + " ».\nEnregistre la scène (Ctrl+S) pour le garder.", "OK");
        }

        [MenuItem("Car VR/Brancher l'aiguille du compteur")]
        public static void BrancherAiguilleCompteurMenu()
        {
            var voiture = Object.FindFirstObjectByType<EzerealCarController>();
            if (voiture == null || voiture.vehicleRB == null)
            {
                EditorUtility.DisplayDialog("Car VR", "Aucune voiture Ezereal dans la scène ouverte.", "OK");
                return;
            }
            BrancherAiguilleCompteur(voiture.vehicleRB.transform, voiture, true);
        }

        /// <summary>Ajoute AiguilleCompteur sur le pivot "SpeedNeedle (1)" de la BMW (ou le règle s'il y est déjà).</summary>
        static void BrancherAiguilleCompteur(Transform racineVoiture, EzerealCarController voiture, bool afficherMessage)
        {
            Transform pivot = FindDeep(racineVoiture, "SpeedNeedle (1)");
            if (pivot == null) pivot = FindDeep(racineVoiture, "SpeedNeedle");
            if (pivot == null)
            {
                if (afficherMessage) EditorUtility.DisplayDialog("Car VR", "Pivot d'aiguille \"SpeedNeedle\" introuvable dans la voiture.", "OK");
                return;
            }

            var aiguille = pivot.GetComponent<CarVR.AiguilleCompteur>();
            if (aiguille == null) aiguille = Undo.AddComponent<CarVR.AiguilleCompteur>(pivot.gameObject);
            Undo.RecordObject(aiguille, "Car VR");
            aiguille.voiture = voiture;
            EditorUtility.SetDirty(aiguille);
            EditorSceneManager.MarkSceneDirty(pivot.gameObject.scene);
            Selection.activeGameObject = pivot.gameObject;

            Debug.Log("[Car VR] Aiguille du compteur branchée sur « " + pivot.name + " » (0 km/h = " + aiguille.angleVitesseZero +
                      "°, " + aiguille.vitesseMaxCadran + " km/h = " + aiguille.angleVitesseMax + "°).");
            if (afficherMessage)
                EditorUtility.DisplayDialog("Car VR", "Aiguille du compteur branchée sur « " + pivot.name + " ».\nEnregistre la scène (Ctrl+S) pour la garder.", "OK");
        }

        static bool IsMVCType(System.Type t)
        {
            string ns = t.Namespace ?? "";
            string asm = t.Assembly.GetName().Name ?? "";
            return ns.StartsWith("MVC") || asm.StartsWith("MVC") || ns.StartsWith("Utilities") || asm.StartsWith("Utilities") ||
                   asm.IndexOf("bxbstudio", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static int StripMVCComponents(GameObject root)
        {
            int removed = 0;
            var types = new System.Collections.Generic.HashSet<string>();
            for (int pass = 0; pass < 5; pass++) // plusieurs passes à cause des [RequireComponent] entre scripts MVC
            {
                bool any = false;
                foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null || !IsMVCType(mb.GetType())) continue;
                    string n = mb.GetType().FullName;
                    Object.DestroyImmediate(mb);
                    if (mb == null) { removed++; types.Add(n); any = true; }
                }
                if (!any) break;
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                removed += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
            Debug.Log("[Car VR] Scripts MVC retirés de la BMW : " + string.Join(", ", types));
            return removed;
        }

        static float WheelRadius(Transform wheelMesh, float fallback)
        {
            var renderers = wheelMesh.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return fallback;
            Bounds b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            float radius = b.extents.y;
            return radius > 0.15f && radius < 0.7f ? radius : fallback;
        }

        static void SetLayerRecursively(GameObject go, int layer)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        static void PlaceBehindWheel(Transform xr, EzerealCarController car, Transform carRoot)
        {
            // BMW : point de vue conducteur prévu par le modèle (tête du conducteur)
            Transform firstPerson = FindDeep(carRoot, "First Person Pivot");
            if (firstPerson != null && !firstPerson.IsChildOf(xr))
            {
                Undo.RecordObject(xr, "Car VR");
                xr.position = firstPerson.position;
                xr.rotation = carRoot.rotation;
                return;
            }

            Transform wheel = car.SteeringWheel;
            if (wheel == null) return;
            Undo.RecordObject(xr, "Car VR");
            xr.position = wheel.position - carRoot.forward * EyeBehindWheel + carRoot.up * EyeAboveWheel;
            xr.rotation = carRoot.rotation;
        }

        static void DisableOtherRigs(GameObject keep)
        {
            foreach (var other in Object.FindObjectsByType<XROrigin>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (other.gameObject == keep) continue;
                Undo.RecordObject(other.gameObject, "Car VR");
                other.gameObject.SetActive(false);
                Debug.Log("[Car VR] Autre XR Origin désactivé : " + other.name);
            }
            // Le XR Interaction Simulator est gardé : il sert à tester sans casque.
        }

        static Transform FindDeep(Transform parent, string name)
        {
            foreach (var t in parent.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
#endif
