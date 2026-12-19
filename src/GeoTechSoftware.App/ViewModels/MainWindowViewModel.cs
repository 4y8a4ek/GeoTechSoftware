using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoTechSoftware.Core.Analysis;
using GeoTechSoftware.Core.IO;
using GeoTechSoftware.Core.Models;
using GeoTechSoftware.Core.Simulation;
using GeoTechSoftware.Core.TestData;
using GeoTechSoftware.App.Rendering;

namespace GeoTechSoftware.App.ViewModels;

public enum RenderMode { Voxel, Mesh }

public partial class MainWindowViewModel : ObservableObject
{
    private readonly TopLevel _topLevel;
    private CancellationTokenSource? _lbmCts;

    private VoxelMesh? _solidVoxelMesh;
    private VoxelMesh? _porousVoxelMesh;
    private int _cachedStride = -1;

    public MainWindowViewModel(TopLevel topLevel)
    {
        _topLevel = topLevel;
        ConsoleMessages.CollectionChanged += (_, _) =>
        {
            while (ConsoleMessages.Count > 500) ConsoleMessages.RemoveAt(0);
        };
        Log("GeoTechSoftware v0.1", LogLevel.Success);
        StatusMessage = "Готово";
    }

    [ObservableProperty] private Volume3D? _volume;
    [ObservableProperty] private string _volumeInfo = "Нет данных";
    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private string _statusRight = "Ready";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private double _porosity;
    [ObservableProperty] private double _permeabilityDarcy;
    [ObservableProperty] private bool _hasVolume;

    [ObservableProperty] private double _tau = 0.8;
    [ObservableProperty] private float _force = 1e-4f;
    [ObservableProperty] private int _maxIterations = 30_000;

    [ObservableProperty] private RenderMode _activeRenderMode = RenderMode.Voxel;
    [ObservableProperty] private bool _showSolid = true;
    [ObservableProperty] private bool _showTetraFaces = true;
    [ObservableProperty] private bool _showVoxelOutlines = true;
    [ObservableProperty] private int _smoothingIterations = 8;
    [ObservableProperty] private int _visualizationStride = 1;
    [ObservableProperty] private string _meshInfo = "—";

    [ObservableProperty] private VoxelMesh? _voxelMesh;
    [ObservableProperty] private TetrahedralMesh? _tetrahedralMesh;

    [ObservableProperty] private double _femPermeabilityDarcy;
    [ObservableProperty] private string _femInfo = "—";

    [ObservableProperty] private string _netGenMaxh = "0.05";

    [ObservableProperty] private WriteableBitmap? _sliceX;
    [ObservableProperty] private WriteableBitmap? _sliceY;
    [ObservableProperty] private WriteableBitmap? _sliceZ;
    [ObservableProperty] private int _sliceXIndex, _sliceYIndex, _sliceZIndex;
    [ObservableProperty] private int _sliceXMax, _sliceYMax, _sliceZMax;

    public ObservableCollection<ProjectItem> ProjectItems { get; } = new();
    public ObservableCollection<ConsoleMessage> ConsoleMessages { get; } = new();
    [ObservableProperty] private ProjectItem? _selectedProjectItem;
    [ObservableProperty] private string _propertiesTitle = "Свойства";
    [ObservableProperty] private string _propertiesBody = "Выберите объект в дереве проекта.";

    public string PorosityText => HasVolume ? $"{Porosity:P2}" : "—";
    public string PermeabilityText => PermeabilityDarcy > 0 ? $"{PermeabilityDarcy:0.###E+0} Д" : "—";

    partial void OnVolumeChanged(Volume3D? value)
    {
        _cachedStride = -1;
        _solidVoxelMesh = null;
        _porousVoxelMesh = null;

        HasVolume = value != null;
        if (value == null) return;

        SliceXMax = value.Width - 1;
        SliceYMax = value.Height - 1;
        SliceZMax = value.Depth - 1;
        SliceXIndex = SliceXMax / 2;
        SliceYIndex = SliceYMax / 2;
        SliceZIndex = SliceZMax / 2;

        VolumeInfo = $"{value.Name}\n{value.Width}×{value.Height}×{value.Depth} · {value.VoxelSizeMicrons:0.##} мкм/вокс";
        RefreshAllSlices();
        RebuildProjectTree();
        _ = BuildVoxelMeshAsync();
    }

    partial void OnPorosityChanged(double value) { OnPropertyChanged(nameof(PorosityText)); RebuildProjectTree(); }
    partial void OnPermeabilityDarcyChanged(double value) { OnPropertyChanged(nameof(PermeabilityText)); RebuildProjectTree(); }
    partial void OnSliceXIndexChanged(int value) => RefreshSliceX();
    partial void OnSliceYIndexChanged(int value) => RefreshSliceY();
    partial void OnSliceZIndexChanged(int value) => RefreshSliceZ();

    partial void OnVoxelMeshChanged(VoxelMesh? value) => RebuildProjectTree();
    partial void OnTetrahedralMeshChanged(TetrahedralMesh? value) => RebuildProjectTree();

    partial void OnShowSolidChanged(bool value)
    {
        if (_solidVoxelMesh != null && _porousVoxelMesh != null)
            VoxelMesh = value ? _solidVoxelMesh : _porousVoxelMesh;
        else
            _ = BuildVoxelMeshAsync();
    }

    partial void OnVisualizationStrideChanged(int value)
    {
        _cachedStride = -1;
        _solidVoxelMesh = null;
        _porousVoxelMesh = null;
        _ = BuildVoxelMeshAsync();
    }

    partial void OnSelectedProjectItemChanged(ProjectItem? value)
    {
        if (value == null) { PropertiesTitle = "Свойства"; PropertiesBody = "—"; return; }
        PropertiesTitle = value.Name;
        PropertiesBody = string.IsNullOrEmpty(value.Detail) ? "(нет свойств)" : value.Detail;
    }

    private void Log(string text, LogLevel level = LogLevel.Info)
    {
        ConsoleMessages.Add(new ConsoleMessage { Level = level, Text = text });
        StatusMessage = text;
    }

    private void RebuildProjectTree()
    {
        var selectedTag = SelectedProjectItem?.Tag;
        ProjectItems.Clear();
        if (Volume is null) return;

        var root = new ProjectItem { Name = "Project", Type = "root", Icon = "▣", IconColor = "#d4d4d4", IsExpanded = true, Tag = "root" };
        var volNode = new ProjectItem
        {
            Name = "Volume",
            Type = "volume",
            Icon = "▦",
            IconColor = "#4ec9b0",
            IsExpanded = true,
            Tag = "volume",
            Detail = $"Размер: {Volume.Width}×{Volume.Height}×{Volume.Depth}\nВокселей: {Volume.TotalVoxels:N0}"
        };
        volNode.Children.Add(new ProjectItem { Name = $"Пористость: {PorosityText}", Type = "result", Icon = "●", IconColor = "#0d99ff", Tag = "porosity", Detail = PorosityText });
        if (PermeabilityDarcy > 0)
            volNode.Children.Add(new ProjectItem { Name = $"Проницаемость: {PermeabilityText}", Type = "result", Icon = "●", IconColor = "#ffb74d", Tag = "permeability", Detail = PermeabilityText });
        root.Children.Add(volNode);

        if (VoxelMesh != null && VoxelMesh.NodeCount > 0)
            root.Children.Add(new ProjectItem { Name = "Voxel Grid", Type = "voxelgrid", Icon = "⊞", IconColor = "#ce9178", Tag = "voxelgrid", Detail = $"Узлов: {VoxelMesh.NodeCount:N0}" });
        if (TetrahedralMesh != null && TetrahedralMesh.TetrahedronCount > 0)
            root.Children.Add(new ProjectItem { Name = "Mesh", Type = "tetra", Icon = "◭", IconColor = "#c586c0", Tag = "tetra", Detail = $"Тетраэдров: {TetrahedralMesh.TetrahedronCount:N0}" });

        ProjectItems.Add(root);
        if (selectedTag != null)
        {
            var found = FindByTag(root, selectedTag);
            if (found != null) SelectedProjectItem = found;
        }
    }

    private static ProjectItem? FindByTag(ProjectItem root, object tag)
    {
        if (Equals(root.Tag, tag)) return root;
        foreach (var c in root.Children) { var f = FindByTag(c, tag); if (f != null) return f; }
        return null;
    }

    private void RefreshSliceX() { if (Volume != null) SliceX = SliceRenderer.Render(Volume, Axis.X, SliceXIndex); }
    private void RefreshSliceY() { if (Volume != null) SliceY = SliceRenderer.Render(Volume, Axis.Y, SliceYIndex); }
    private void RefreshSliceZ() { if (Volume != null) SliceZ = SliceRenderer.Render(Volume, Axis.Z, SliceZIndex); }

    private void RefreshAllSlices()
    {
        if (Volume == null) return;
        SliceX = SliceRenderer.Render(Volume, Axis.X, SliceXIndex);
        SliceY = SliceRenderer.Render(Volume, Axis.Y, SliceYIndex);
        SliceZ = SliceRenderer.Render(Volume, Axis.Z, SliceZIndex);
        Porosity = PorosityCalculator.Compute(Volume).Porosity;
    }

    private async Task BuildVoxelMeshAsync()
    {
        var rawVol = Volume;
        if (rawVol == null) return;

        int stride = Math.Max(1, VisualizationStride);

        const long MaxSafeNodes = 5_000_000;
        long approxNodes = rawVol.TotalVoxels / ((long)stride * stride * stride);
        if (approxNodes > MaxSafeNodes)
        {
            int orig = stride;
            while ((rawVol.TotalVoxels / ((long)stride * stride * stride)) > MaxSafeNodes && stride < 64)
                stride++;
            Log($"Stride увеличен для памяти: {orig} → {stride}", LogLevel.Info);
        }

        if (_cachedStride == stride && _solidVoxelMesh != null && _porousVoxelMesh != null)
        {
            VoxelMesh = ShowSolid ? _solidVoxelMesh : _porousVoxelMesh;
            return;
        }

        try
        {
            var solidTask = Task.Run(() => VoxelMeshBuilder.Build(rawVol, stride, true));
            var porousTask = Task.Run(() => VoxelMeshBuilder.Build(rawVol, stride, false));
            await Task.WhenAll(solidTask, porousTask);

            _solidVoxelMesh = solidTask.Result;
            _porousVoxelMesh = porousTask.Result;
            _cachedStride = stride;

            VoxelMesh = ShowSolid ? _solidVoxelMesh : _porousVoxelMesh;
            MeshInfo = $"Voxel: твёрд {_solidVoxelMesh.NodeCount:N0} · поры {_porousVoxelMesh.NodeCount:N0} · stride {stride}";
        }
        catch (OutOfMemoryException) { Log("Не хватило памяти для voxel. Увеличьте Stride.", LogLevel.Error); }
        catch (Exception ex) { Log("Ошибка voxel: " + ex.Message, LogLevel.Error); }
    }

    [RelayCommand]
    private async Task RunNetGen()
    {
        if (Volume == null || IsBusy) return;
        IsBusy = true;
        Log("Тетраэдрализация через NetGen...", LogLevel.Info);

        try
        {
            int stride = Math.Max(1, VisualizationStride);
            bool showSolid = ShowSolid;

            string baseDir = AppContext.BaseDirectory;
            string pythonExe = Path.Combine(baseDir, "python", "python.exe");
            string scriptPath = Path.Combine(baseDir, "Scripts", "netgen_mesher.py");

            if (!File.Exists(pythonExe) || !File.Exists(scriptPath))
            {
                Log("Не найден Python или скрипт NetGen.", LogLevel.Error);
                return;
            }

            float maxh = 0.05f;
            float.TryParse(NetGenMaxh, NumberStyles.Float, CultureInfo.InvariantCulture, out maxh);

            var tetMesh = await Task.Run(() =>
            {
                try
                {
                    return NetGenPythonService.GenerateFromVolume(
                        Volume, showSolid, stride,
                        pythonExe, scriptPath, maxh,
                        timeoutMs: 600_000,
                        log: msg => Dispatcher.UIThread.Post(() =>
                            Log(msg, msg.Contains("❌") ? LogLevel.Error : LogLevel.Info)));
                }
                catch (Exception ex)
                {
                    Dispatcher.UIThread.Post(() => Log("Критическая ошибка в NetGen: " + ex.Message, LogLevel.Error));
                    return TetrahedralMesh.Empty;
                }
            });

            if (tetMesh.TetrahedronCount == 0)
            {
                Log("NetGen вернул пустую сетку (см. логи выше).", LogLevel.Warning);
                return;
            }

            TetrahedralMesh = tetMesh;
            Log($"NetGen: {tetMesh.Nodes.Length:N0} узлов, {tetMesh.TetrahedronCount:N0} тетраэдров", LogLevel.Success);
        }
        catch (Exception ex)
        {
            Log("Ошибка NetGen: " + ex.Message, LogLevel.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenRaw()
    {
        var files = await _topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Открыть RAW",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("RAW") { Patterns = new[] { "*.raw" } } }
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await LoadFileAsync(path);
    }

    private async Task LoadFileAsync(string path)
    {
        IsBusy = true; Log($"Чтение: {Path.GetFileName(path)}", LogLevel.Info);
        try { Volume = await Task.Run(() => RawVolumeReader.Read(path)); Log("Загружено", LogLevel.Success); }
        catch (Exception ex) { Log("Ошибка: " + ex.Message, LogLevel.Error); }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void Generate()
    {
        IsBusy = true; Log("Генерация теста...", LogLevel.Info);
        try { Volume = SyntheticVolumeGenerator.GenerateSpherePacking(64); Log("Готово", LogLevel.Success); }
        catch (Exception ex) { Log("Ошибка: " + ex.Message, LogLevel.Error); }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void Subsample()
    {
        if (Volume == null) return;
        Volume = Volume.SubsampleMajority(2);
        Log($"Subsample ×2 → {Volume.Width}³", LogLevel.Info);
    }

    [RelayCommand] private void StopLbm() => _lbmCts?.Cancel();

    [RelayCommand]
    private async Task RunLbm()
    {
        if (Volume == null || IsBusy) return;
        IsBusy = true; Progress = 0; _lbmCts = new CancellationTokenSource();
        try
        {
            var p = new LbmParameters { Tau = Tau, BodyForce = Force, MaxIterations = MaxIterations };
            var progress = new Progress<LbmProgress>(pr =>
            {
                Progress = 100.0 * pr.Iteration / pr.MaxIterations;
                StatusMessage = $"LBM {pr.Iteration}/{pr.MaxIterations}";
            });
            var result = await Task.Run(() => LbmSolver.Solve(Volume, p, progress, _lbmCts.Token), _lbmCts.Token);
            PermeabilityDarcy = result.PermeabilityDarcy;
            Log($"LBM: k = {result.PermeabilityDarcy:0.###E+0} Д", LogLevel.Success);
        }
        catch (OperationCanceledException) { Log("LBM остановлен", LogLevel.Warning); }
        catch (Exception ex) { Log("Ошибка LBM: " + ex.Message, LogLevel.Error); }
        finally { IsBusy = false; _lbmCts = null; }
    }

    [RelayCommand]
    private async Task RunFem()
    {
        if (Volume == null || IsBusy) return;
        IsBusy = true; Progress = 0;

        try
        {
            int stride = Math.Max(1, VisualizationStride);
            Log($"МКЭ Дарси (stride {stride})...", LogLevel.Info);

            var result = await Task.Run(() => FemDarcySolver.Solve(Volume, stride, 1.0));
            FemPermeabilityDarcy = result.PermeabilityDarcy;

            FemInfo = $"k = {result.PermeabilityDarcy:0.###E+0} Д · " +
                      $"{result.NodeCount:N0} узлов · {result.TetCount:N0} тетр · " +
                      $"{result.Iterations} итер · {(result.Converged ? "OK" : "НЕ сошлось")}";
            Log($"МКЭ: k = {result.PermeabilityDarcy:0.###E+0} Д ({result.TetCount:N0} элементов)", LogLevel.Success);
        }
        catch (Exception ex) { Log("Ошибка МКЭ: " + ex.Message, LogLevel.Error); }
        finally { IsBusy = false; }
    }

    [RelayCommand] private void Exit() => Environment.Exit(0);
    [RelayCommand] private void ClearConsole() => ConsoleMessages.Clear();
    [RelayCommand] private void About() => Log("GeoTechSoftware v0.1", LogLevel.Info);
}