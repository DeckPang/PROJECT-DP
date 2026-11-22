using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// 프로토타입 Windows 빌드. 메뉴: Tools > DeckPang > Build Windows
/// 결과물: 프로젝트 폴더/Build/Windows/DeckPang.exe (Build 폴더는 .gitignore 대상)
/// </summary>
public static class DeckPangBuild
{
    private const string OutputDir  = "Build/Windows";
    private const string ExeName    = "DeckPang.exe";
    private const string ReportPath = "Build/build_report.txt";

    [MenuItem("Tools/DeckPang/Build Windows")]
    public static void BuildWindows()
    {
        string[] scenes = EditorBuildSettings.scenes
            .Where(s => s.enabled)
            .Select(s => s.path)
            .ToArray();

        // 한 PC에서 창을 여러 개 띄워 호스트/참가를 함께 테스트할 수 있도록 창 모드로 빌드합니다.
        PlayerSettings.fullScreenMode      = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth  = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.resizableWindow     = true;
        PlayerSettings.runInBackground     = true;   // 창이 포커스를 잃어도 네트워크 진행

        var options = new BuildPlayerOptions
        {
            scenes           = scenes,
            locationPathName = Path.Combine(OutputDir, ExeName),
            target           = BuildTarget.StandaloneWindows64,
            options          = BuildOptions.None,
        };

        BuildReport  report  = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;

        var text = new StringBuilder();
        text.AppendLine($"result: {summary.result}");
        text.AppendLine($"output: {summary.outputPath}");
        text.AppendLine($"size:   {summary.totalSize / (1024f * 1024f):0.0} MB");
        text.AppendLine($"time:   {summary.totalTime}");
        text.AppendLine($"errors: {summary.totalErrors}, warnings: {summary.totalWarnings}");
        text.AppendLine("scenes:");
        foreach (string scene in scenes) text.AppendLine($"  {scene}");

        foreach (BuildStep step in report.steps)
            foreach (BuildStepMessage message in step.messages)
                if (message.type == LogType.Error || message.type == LogType.Exception)
                    text.AppendLine($"[{step.name}] {message.content}");

        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, text.ToString());

        if (summary.result == BuildResult.Succeeded)
            Debug.Log($"[DeckPangBuild] 빌드 성공 → {summary.outputPath}\n{text}");
        else
            Debug.LogError($"[DeckPangBuild] 빌드 실패\n{text}");
    }
}
