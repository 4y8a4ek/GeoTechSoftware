using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.Simulation;

public static class NetGenPythonService
{
    public static TetrahedralMesh GenerateFromVolume(
        Volume3D volume,
        bool showSolid,
        int stride,
        string pythonExePath,
        string scriptPath,
        float maxh = 0.05f,
        int timeoutMs = 300_000,
        Action<string>? log = null)
    {
        void L(string msg) => log?.Invoke(msg);

        string tempDir = Path.Combine(Path.GetTempPath(), "GeoTechNetGen_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        string stlPath = Path.Combine(tempDir, "voxels.stl");
        string txtPath = Path.Combine(tempDir, "volume.txt");

        try
        {
            // 1. Пишем воксельный STL
            L("[NetGen] Запись воксельного STL...");
            VoxelStlWriter.Write(volume, showSolid, stride, stlPath);
            var stlInfo = new FileInfo(stlPath);
            L($"[NetGen] STL записан: {stlInfo.Length / 1024 / 1024} МБ");

            // 2. Запуск Python
            L("[NetGen] Запуск Python-процесса...");
            var psi = new ProcessStartInfo
            {
                FileName = pythonExePath,
                Arguments = $"\"{scriptPath}\" \"{stlPath}\" \"{txtPath}\" {maxh.ToString(CultureInfo.InvariantCulture)}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(scriptPath) ?? "."
            };

            using var process = new Process { StartInfo = psi };

            // Используем потокобезопасные очереди вместо StringBuilder
            var stdoutLines = new ConcurrentQueue<string>();
            var stderrLines = new ConcurrentQueue<string>();

            process.OutputDataReceived += (s, e) =>
            {
                if (e.Data != null)
                {
                    stdoutLines.Enqueue(e.Data);
                    L("[PY] " + e.Data);
                }
            };
            process.ErrorDataReceived += (s, e) =>
            {
                if (e.Data != null)
                {
                    stderrLines.Enqueue(e.Data);
                    L("[PY-ERR] " + e.Data);
                }
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            bool exited = process.WaitForExit(timeoutMs);

            // Даем время фоновым потокам дочитать оставшиеся данные
            process.WaitForExit();

            if (!exited)
            {
                try { process.Kill(); } catch { }
                L($"[NetGen] ❌ Таймаут {timeoutMs / 1000} сек.");
                return TetrahedralMesh.Empty;
            }

            if (process.ExitCode != 0 || !File.Exists(txtPath))
            {
                L($"[NetGen] ❌ Python завершился с кодом {process.ExitCode}.");
                if (process.ExitCode == -1073741819)
                    L("[NetGen] ⚠ Это ошибка Access Violation (SEGV). Скорее всего, NetGen не может обработать эту геометрию.");

                return TetrahedralMesh.Empty;
            }

            // 3. Парсинг
            L("[NetGen] Парсинг результатов...");
            var mesh = ParseTxt(txtPath);
            L($"[NetGen] ✅ Успех: {mesh.Nodes.Length:N0} узлов, {mesh.TetrahedronCount:N0} тетраэдров");
            return mesh;
        }
        catch (Exception ex)
        {
            L("[NetGen] ❌ Исключение C#: " + ex.Message);
            return TetrahedralMesh.Empty;
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    private static TetrahedralMesh ParseTxt(string txtPath)
    {
        var lines = File.ReadAllLines(txtPath);
        if (lines.Length < 2)
            throw new InvalidDataException("Файл результата пуст или поврежден.");

        int nodeCount = int.Parse(lines[0].Trim());
        var nodes = new Vector3[nodeCount];

        for (int i = 0; i < nodeCount; i++)
        {
            var parts = lines[1 + i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            nodes[i] = new Vector3(
                float.Parse(parts[0], CultureInfo.InvariantCulture),
                float.Parse(parts[1], CultureInfo.InvariantCulture),
                float.Parse(parts[2], CultureInfo.InvariantCulture));
        }

        int tetCount = int.Parse(lines[1 + nodeCount].Trim());
        var tets = new int[tetCount * 4];

        for (int i = 0; i < tetCount; i++)
        {
            var parts = lines[2 + nodeCount + i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int k = 0; k < 4; k++)
                tets[i * 4 + k] = int.Parse(parts[k], CultureInfo.InvariantCulture);
        }

        return new TetrahedralMesh { Nodes = nodes, Tetrahedra = tets };
    }
}