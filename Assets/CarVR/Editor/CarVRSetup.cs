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

        static void PlaceBehindWheel(Transform xr, EzerealCarController car, Transform carRoot)
        {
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
