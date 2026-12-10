using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Survivor.EditorTools
{
    /// <summary>
    /// Unity 위쪽 메뉴에 "IdleRPG"를 만들어서, 안드로이드 빌드 설정과 APK 빌드를 버튼 하나로 해요.
    /// </summary>
    public static class SurvivorBuild
    {
        const string ApkPath = "Builds/DungeonSurvivor.apk";

        [MenuItem("던전서바이버/1. 안드로이드 빌드 설정 적용")]
        public static void SetupMenu() => Setup(true);

        [MenuItem("던전서바이버/2. 안드로이드 APK 빌드")]
        public static void BuildApk()
        {
            if (!Setup(false)) return;

            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            EditorUserBuildSettings.buildAppBundle = false; // .aab 대신 폰에 바로 설치할 수 있는 .apk
            var report = BuildPipeline.BuildPlayer(scenes, ApkPath, BuildTarget.Android, BuildOptions.None);

            if (report.summary.result == BuildResult.Succeeded)
            {
                EditorUtility.DisplayDialog("빌드 성공",
                    "APK를 만들었어요.\n" + ApkPath + "\n\n이 파일을 폰으로 옮겨서 설치하면 돼요.", "확인");
                EditorUtility.RevealInFinder(ApkPath);
            }
            else
            {
                EditorUtility.DisplayDialog("빌드 실패",
                    "빌드하지 못했어요. Console 창의 빨간 오류를 확인해 주세요.", "확인");
            }
        }

        static bool Setup(bool showDone)
        {
            // 1. 지금 열려 있는 씬을 빌드 목록에 넣어요 (게임은 어느 씬에서든 자동으로 시작돼요)
            var scene = EditorSceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path))
            {
                EditorUtility.DisplayDialog("씬을 먼저 저장해 주세요",
                    "File > Save 로 지금 씬을 저장한 다음 다시 눌러 주세요.", "확인");
                return false;
            }
            if (!EditorBuildSettings.scenes.Any(s => s.enabled && s.path == scene.path))
            {
                EditorBuildSettings.scenes = EditorBuildSettings.scenes
                    .Where(s => s.path != scene.path)
                    .Append(new EditorBuildSettingsScene(scene.path, true))
                    .ToArray();
            }

            // 2. 폰 설정: 세로 화면, 앱 이름, 패키지 이름
            PlayerSettings.productName = "던전 서바이버";
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.dungeonsurvivor.game");

            // 3. 코드에서 이름으로 찾는 셰이더가 빌드에서 빠지지 않게 넣어요
            //    (GUI/Text Shader 같은 Unity 기본 내장 리소스는 넣으면 빌드가 깨져서, 들어가 있으면 빼요)
            RemoveBuiltinDefaultShaders();
            AddAlwaysIncludedShader("Sprites/Default");
            AddAlwaysIncludedShader("Standard");
            AddAlwaysIncludedShader("Universal Render Pipeline/Lit");
            AddAlwaysIncludedShader("Universal Render Pipeline/2D/Sprite-Unlit-Default");

            // 4. 빌드 대상을 안드로이드로 바꿔요 (Android Build Support 모듈이 필요해요)
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android &&
                !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
            {
                EditorUtility.DisplayDialog("Android 모듈이 없어요",
                    "Unity Hub > 설치 > 이 버전의 톱니바퀴 > 모듈 추가에서\n" +
                    "Android Build Support (OpenJDK, Android SDK & NDK 포함)를 설치한 뒤 다시 눌러 주세요.", "확인");
                return false;
            }

            if (showDone)
                EditorUtility.DisplayDialog("설정 완료",
                    "안드로이드 빌드 설정을 적용했어요.\n이제 던전서바이버 > 2. 안드로이드 APK 빌드를 누르면 돼요.", "확인");
            return true;
        }

        // "Library/unity default resources"에 들어 있는 셰이더는 Always Included 목록에 있으면 안 돼요
        static void RemoveBuiltinDefaultShaders()
        {
            var gs = AssetDatabase.LoadAssetAtPath<GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
            if (gs == null) return;
            var so = new SerializedObject(gs);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            bool changed = false;
            for (int i = list.arraySize - 1; i >= 0; i--)
            {
                var obj = list.GetArrayElementAtIndex(i).objectReferenceValue;
                if (obj != null && AssetDatabase.GetAssetPath(obj) == "Library/unity default resources")
                {
                    list.GetArrayElementAtIndex(i).objectReferenceValue = null;
                    list.DeleteArrayElementAtIndex(i);
                    changed = true;
                }
            }
            if (changed)
            {
                so.ApplyModifiedProperties();
                AssetDatabase.SaveAssets();
            }
        }

        static void AddAlwaysIncludedShader(string name)
        {
            var shader = Shader.Find(name);
            if (shader == null) return; // 이 프로젝트에 없는 셰이더는 건너뛰어요
            if (AssetDatabase.GetAssetPath(shader) == "Library/unity default resources") return; // 기본 내장은 넣지 않아요

            var gs = AssetDatabase.LoadAssetAtPath<GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
            if (gs == null) return;
            var so = new SerializedObject(gs);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader) return;
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
        }
    }
}
