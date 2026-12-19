#if UNITY_EDITOR
using System.IO;
using Unity.InferenceEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace RehabTrainer.AI.Editor
{
    /// <summary>
    /// Editor utility that builds and wires:
    ///   1. Assets/Scripts/AI/Prefabs/PoseAIPipeline.prefab (reusable prefab for Main.unity merge)
    ///   2. Assets/Scenes/Test_AI.unity (Role A standalone test scene with 3D stage + webcam preview + telemetry HUD)
    /// Automatically generates Test_AI.unity once if missing when opening the project in Unity Editor,
    /// and can also be triggered anytime via top menu: RehabTrainer -> AI -> Build Test_AI Scene & Prefab.
    /// </summary>
    [InitializeOnLoad]
    public static class BuildTestAIScene
    {
        private const string PoseDetectionModelPath = "Assets/ONNX/pose_detection.onnx";
        private const string PoseLandmarksModelPath = "Assets/ONNX/pose_landmarks_detector_lite.onnx";
        private const string PreprocessShaderPath = "Assets/Scripts/AI/Shaders/BlazePosePreprocess.shader";
        private const string PrefabDirectory = "Assets/Scripts/AI/Prefabs";
        private const string PrefabPath = PrefabDirectory + "/PoseAIPipeline.prefab";
        private const string ScenePath = "Assets/Scenes/Test_AI.unity";

        static BuildTestAIScene()
        {
            EditorApplication.delayCall += AutoBuildIfMissing;
        }

        private static void AutoBuildIfMissing()
        {
            if (Application.isBatchMode ||
                EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorApplication.isCompiling ||
                EditorApplication.isUpdating)
            {
                return;
            }

            if (File.Exists(ScenePath))
                return;

            ModelAsset detModel = AssetDatabase.LoadAssetAtPath<ModelAsset>(PoseDetectionModelPath);
            ModelAsset lmModel = AssetDatabase.LoadAssetAtPath<ModelAsset>(PoseLandmarksModelPath);
            if (detModel == null || lmModel == null)
                return;

            Debug.Log("[BuildTestAIScene] Test_AI.unity not found — automatically generating Role A Test Scene & Prefab...");
            BuildSceneAndPrefab(openSceneAfterBuild: true);
        }

        [MenuItem("RehabTrainer/AI/Build Test_AI Scene & Prefab", priority = 10)]
        public static void MenuBuildSceneAndPrefab()
        {
            BuildSceneAndPrefab(openSceneAfterBuild: true);
        }

        public static void BuildSceneAndPrefab(bool openSceneAfterBuild = true)
        {
            ModelAsset detModel = AssetDatabase.LoadAssetAtPath<ModelAsset>(PoseDetectionModelPath);
            ModelAsset lmModel = AssetDatabase.LoadAssetAtPath<ModelAsset>(PoseLandmarksModelPath);
            Shader prepShader = AssetDatabase.LoadAssetAtPath<Shader>(PreprocessShaderPath);

            if (detModel == null || lmModel == null)
            {
                Debug.LogError(
                    $"[BuildTestAIScene] Could not load ONNX ModelAssets at '{PoseDetectionModelPath}' and '{PoseLandmarksModelPath}'. " +
                    "Verify that com.unity.ai.inference has finished importing the ONNX files.");
                return;
            }

            EnsureFolderExists("Assets/Scripts/AI", "Prefabs");
            EnsureFolderExists("Assets", "Scenes");

            // 1. Create / update reusable PoseAIPipeline.prefab
            GameObject tempPipelineGo = new GameObject("PoseAIPipeline");
            CameraFrameProvider camProvider = tempPipelineGo.AddComponent<CameraFrameProvider>();
            PosePipelineController pipelineCtrl = tempPipelineGo.AddComponent<PosePipelineController>();

            SerializedObject soCam = new SerializedObject(camProvider);
            if (prepShader != null)
            {
                soCam.FindProperty("preprocessShader").objectReferenceValue = prepShader;
            }
            soCam.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject soPipe = new SerializedObject(pipelineCtrl);
            soPipe.FindProperty("poseDetectionModel").objectReferenceValue = detModel;
            soPipe.FindProperty("poseLandmarksModel").objectReferenceValue = lmModel;
            if (prepShader != null)
            {
                soPipe.FindProperty("preprocessShader").objectReferenceValue = prepShader;
            }
            soPipe.ApplyModifiedPropertiesWithoutUndo();

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(tempPipelineGo, PrefabPath);
            Object.DestroyImmediate(tempPipelineGo);

            // 2. Build Test_AI.unity scene
            Scene testScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Main Camera positioned to frame the 3D skeleton standing at (0, 0..1.8, 2.5)
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.13f, 0.18f, 1f);
            cam.fieldOfView = 52f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 50f;
            camGo.transform.position = new Vector3(0.35f, 1.05f, -0.35f);
            camGo.transform.LookAt(new Vector3(0f, 0.90f, 2.50f));
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<UniversalAdditionalCameraData>();

            // Directional Light
            GameObject lightGo = new GameObject("Directional Light");
            Light dirLight = lightGo.AddComponent<Light>();
            dirLight.type = LightType.Directional;
            dirLight.intensity = 1.2f;
            dirLight.color = new Color(0.96f, 0.98f, 1.0f);
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            lightGo.AddComponent<UniversalAdditionalLightData>();

            // Subtle reference floor platform at (0, 0, 2.5) so 3D depth and foot grounding are clear
            GameObject stageRoot = new GameObject("Stage_3DReference");
            GameObject floorDisc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            floorDisc.name = "SkeletonFloorPlatform";
            floorDisc.transform.SetParent(stageRoot.transform, false);
            floorDisc.transform.position = new Vector3(0f, -0.015f, 2.5f);
            floorDisc.transform.localScale = new Vector3(1.8f, 0.015f, 1.8f);

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader != null)
            {
                string floorMatPath = PrefabDirectory + "/TestAI_Floor.mat";
                Material floorMat = AssetDatabase.LoadAssetAtPath<Material>(floorMatPath);
                if (floorMat == null)
                {
                    floorMat = new Material(litShader)
                    {
                        color = new Color(0.16f, 0.22f, 0.30f, 1f)
                    };
                    AssetDatabase.CreateAsset(floorMat, floorMatPath);
                }
                Renderer floorRend = floorDisc.GetComponent<Renderer>();
                if (floorRend != null)
                    floorRend.sharedMaterial = floorMat;
            }

            // Skeleton Origin Anchor at (0, 0, 2.5) — identity rotation matches +X right, +Y up, -Z toward camera
            GameObject anchorGo = new GameObject("SkeletonOriginAnchor");
            anchorGo.transform.position = new Vector3(0f, 0f, 2.5f);
            anchorGo.transform.rotation = Quaternion.identity;

            // Instantiate PoseAIPipeline prefab into the scene
            GameObject pipelineInstance = (GameObject)PrefabUtility.InstantiatePrefab(savedPrefab, testScene);
            PosePipelineController instanceCtrl = pipelineInstance.GetComponent<PosePipelineController>();
            SerializedObject soInstance = new SerializedObject(instanceCtrl);
            soInstance.FindProperty("skeletonOrigin").objectReferenceValue = anchorGo.transform;
            soInstance.ApplyModifiedPropertiesWithoutUndo();

            // Add TestAIDebugView visualizer
            GameObject debugGo = new GameObject("TestAI_DebugVisualizer");
            TestAIDebugView debugView = debugGo.AddComponent<TestAIDebugView>();
            SerializedObject soDebug = new SerializedObject(debugView);
            soDebug.FindProperty("pipeline").objectReferenceValue = instanceCtrl;
            soDebug.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(testScene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            if (openSceneAfterBuild)
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            Debug.Log($"[BuildTestAIScene] Successfully built '{PrefabPath}' and '{ScenePath}'!");
        }

        private static void EnsureFolderExists(string parentFolder, string newFolderName)
        {
            string fullPath = $"{parentFolder}/{newFolderName}";
            if (!AssetDatabase.IsValidFolder(fullPath))
            {
                AssetDatabase.CreateFolder(parentFolder, newFolderName);
            }
        }
    }
}
#endif
