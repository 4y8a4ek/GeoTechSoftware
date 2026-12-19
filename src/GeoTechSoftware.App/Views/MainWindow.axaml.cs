using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Aura3D.Avalonia;
using Aura3D.Core.Scenes;
using Aura3D.Core.Geometries;
using Aura3D.Core.Nodes;
using Aura3D.Core.Resources;
using GeoTechSoftware.App;
using GeoTechSoftware.App.ViewModels;
using GeoTechSoftware.Core.Analysis;   // ← ДОБАВЛЕНО: здесь VoxelMesh
using GeoTechSoftware.Core.Models;

// Разрешаем неоднозначности имён
using Geometry = Aura3D.Core.Resources.Geometry;
using Point = Avalonia.Point;

namespace GeoTechSoftware.App.Views;

public class EnumToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value == null || parameter == null) return false;
        return value.ToString() == parameter.ToString();
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool b && b && parameter != null)
            return Enum.Parse(targetType, parameter.ToString()!);
        return Avalonia.Data.BindingOperations.DoNothing;
    }
}

public partial class MainWindow : Window
{
    private Aura3DView? _view;
    private MainWindowViewModel? _vm;
    private readonly List<Node> _currentNodes = new();
    private DirectionalLight? _sun;

    private float _radiusMultiplier = 1.0f;
    private float _theta = MathF.PI / 4;
    private float _phi = MathF.PI / 3;
    private bool _isDragging;
    private Point _lastMousePosition;

    public MainWindow()
    {
        StartupLogger.Log("MainWindow.ctor start");
        try { InitializeComponent(); } catch (Exception ex) { StartupLogger.Log($"Init CRASH: {ex}"); throw; }
        try { _vm = new MainWindowViewModel(this); DataContext = _vm; } catch (Exception ex) { StartupLogger.Log($"VM CRASH: {ex}"); throw; }
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnSceneInitialized(object? sender, InitializedRoutedEventArgs args)
    {
        try
        {
            _view = (Aura3DView)sender!;
            var scene = args.Scene;

            scene.Background = Texture.CreateFromColor(System.Drawing.Color.FromArgb(25, 28, 33));
            scene.RenderPipeline.Settings.AmbientIntensity = 0.15f;
            scene.RenderPipeline.Settings.ToneMappingExposure = 1.2f;

            _sun = new DirectionalLight
            {
                LightColor = System.Drawing.Color.White,
                Irradiance = 120000,
                RotationDegrees = new Vector3(-35f, -45f, 0f),
                CastShadow = true
            };
            _sun.ShadowConfig.Width = 10;
            _sun.ShadowConfig.Height = 10;
            _sun.ShadowConfig.NearPlane = 0.1f;
            _sun.ShadowConfig.FarPlane = 50f;
            _view.AddNode(_sun);
            scene.MainDirectionalLight = _sun;

            var fillLight = new DirectionalLight
            {
                LightColor = System.Drawing.Color.FromArgb(100, 120, 150),
                Irradiance = 25000,
                RotationDegrees = new Vector3(45f, 135f, 0f),
                CastShadow = false
            };
            _view.AddNode(fillLight);

            UpdateCamera();

            _view.PointerPressed += OnPointerPressed;
            _view.PointerMoved += OnPointerMoved;
            _view.PointerReleased += OnPointerReleased;
            _view.PointerWheelChanged += OnPointerWheelChanged;

            if (_vm != null) _vm.PropertyChanged += OnViewModelPropertyChanged;

            Update3DScene();
        }
        catch (Exception ex) { StartupLogger.Log($"Exception in SceneInitialized: {ex}"); }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var p = e.GetCurrentPoint(_view);
        if (p.Properties.IsLeftButtonPressed || p.Properties.IsRightButtonPressed)
        {
            _isDragging = true;
            _lastMousePosition = p.Position;
            e.Pointer.Capture(_view);
        }
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging) return;
        var p = e.GetCurrentPoint(_view);
        var d = p.Position - _lastMousePosition;
        _lastMousePosition = p.Position;
        _theta -= (float)d.X * 0.01f;
        _phi = Math.Clamp(_phi - (float)d.Y * 0.01f, 0.05f, MathF.PI - 0.05f);
        UpdateCamera();
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _isDragging = false;
        e.Pointer.Capture(null);
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        _radiusMultiplier = MathF.Max(_radiusMultiplier * MathF.Pow(0.9f, (float)e.Delta.Y), 0.05f);
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        if (_view == null) return;
        float r = 1.8f * _radiusMultiplier;
        var cam = _view.MainCamera;
        cam.Position = new Vector3(
            r * MathF.Sin(_phi) * MathF.Sin(_theta),
            r * MathF.Cos(_phi),
            r * MathF.Sin(_phi) * MathF.Cos(_theta));
        cam.LookAt(Vector3.Zero);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.ActiveRenderMode)
            or nameof(MainWindowViewModel.VoxelMesh)
            or nameof(MainWindowViewModel.TetrahedralMesh)
            or nameof(MainWindowViewModel.ShowSolid)
            or nameof(MainWindowViewModel.ShowVoxelOutlines)
            or nameof(MainWindowViewModel.ShowTetraFaces))
        {
            Dispatcher.UIThread.Post(Update3DScene);
        }
    }

    private void Update3DScene()
    {
        if (_view == null || _vm == null) return;
        try
        {
            var scene = _view.Scene;
            if (scene != null)
                foreach (var n in _currentNodes) try { scene.RemoveNode(n); } catch { }
            _currentNodes.Clear();

            if (_vm.Volume == null) return;

            var fill = _vm.ShowSolid
                ? System.Drawing.Color.FromArgb(255, 210, 140)
                : System.Drawing.Color.FromArgb(0, 220, 255);
            var outline = System.Drawing.Color.FromArgb(20, 20, 30);

            switch (_vm.ActiveRenderMode)
            {
                case RenderMode.Voxel when _vm.VoxelMesh != null:
                    AddNode(CreateInstancedVoxelNode(_vm.VoxelMesh, fill));
                    if (_vm.ShowVoxelOutlines)
                    {
                        var o = CreateVoxelOutlineNode(_vm.VoxelMesh, outline);
                        if (o != null) AddNode(o);
                    }
                    break;

                case RenderMode.Mesh when _vm.TetrahedralMesh != null:
                    var surfaceNode = CreateTetraBoundarySurface(_vm.TetrahedralMesh, fill);
                    if (surfaceNode != null) AddNode(surfaceNode);
                    if (_vm.ShowTetraFaces)
                    {
                        var edgesNode = CreateTetraEdges(_vm.TetrahedralMesh, outline);
                        if (edgesNode != null) AddNode(edgesNode);
                    }
                    break;
            }

            StartupLogger.Log($"Scene updated: {_vm.ActiveRenderMode}");
        }
        catch (Exception ex) { StartupLogger.Log($"Error updating scene: {ex.Message}"); }
    }

    private void AddNode(Node? node)
    {
        if (node == null || _view == null) return;
        _view.AddNode(node);
        _currentNodes.Add(node);
    }

    // === Voxel: инстансированные кубики ===
    private Node CreateInstancedVoxelNode(VoxelMesh source, System.Drawing.Color color)
    {
        float size = source.VoxelSize;
        var cubeGeom = new BoxGeometry(size, size, size);
        var cubeMat = new Material();
        cubeMat.SetTexture("BaseColor", Texture.CreateFromColor(color));

        var template = new Mesh { Geometry = cubeGeom, Material = cubeMat };
        var instanced = InstancedMesh.FromMesh(template);

        foreach (var node in source.Nodes)
            instanced.AddInstance(Matrix4x4.CreateTranslation(node.X, node.Y, node.Z));

        return instanced;
    }

    // === Voxel: outline ===
    private Node? CreateVoxelOutlineNode(VoxelMesh source, System.Drawing.Color color)
    {
        if (source.NodeCount == 0) return null;

        float h = source.VoxelSize * 0.5f * 1.005f;
        var edgeSet = new HashSet<((long, long, long) A, (long, long, long) B)>();
        long q = 100000;
        long Q(float v) => (long)MathF.Round(v * q);

        foreach (var node in source.Nodes)
        {
            float x = node.X, y = node.Y, z = node.Z;
            var c = new (float X, float Y, float Z)[]
            {
                (x-h, y-h, z-h), (x+h, y-h, z-h), (x+h, y+h, z-h), (x-h, y+h, z-h),
                (x-h, y-h, z+h), (x+h, y-h, z+h), (x+h, y+h, z+h), (x-h, y+h, z+h)
            };
            int[,] edges = { { 0, 1 }, { 1, 2 }, { 2, 3 }, { 3, 0 }, { 4, 5 }, { 5, 6 }, { 6, 7 }, { 7, 4 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 } };

            for (int i = 0; i < 12; i++)
            {
                var a = c[edges[i, 0]];
                var b = c[edges[i, 1]];
                var ka = (Q(a.X), Q(a.Y), Q(a.Z));
                var kb = (Q(b.X), Q(b.Y), Q(b.Z));
                if (ka.CompareTo(kb) > 0) (ka, kb) = (kb, ka);
                edgeSet.Add((ka, kb));
            }
        }

        var positions = new List<float>(edgeSet.Count * 6);
        float invQ = 1f / q;
        foreach (var (a, b) in edgeSet)
        {
            positions.Add(a.Item1 * invQ); positions.Add(a.Item2 * invQ); positions.Add(a.Item3 * invQ);
            positions.Add(b.Item1 * invQ); positions.Add(b.Item2 * invQ); positions.Add(b.Item3 * invQ);
        }

        var geom = new Geometry { PrimitiveType = PrimitiveType.Lines };
        geom.SetVertexAttribute(BuildInVertexAttribute.Position, 3, positions);

        var mat = new Material();
        mat.SetTexture("BaseColor", Texture.CreateFromColor(color));
        return new Mesh { Geometry = geom, Material = mat };
    }

    // === Mesh: сглаженная граница (только внешние треугольники + smooth normals) ===
    private Mesh? CreateTetraBoundarySurface(TetrahedralMesh source, System.Drawing.Color color)
    {
        if (source.Faces.Count == 0) return null;

        int minInner = source.OriginalSurfaceVertexCount;
        var positions = new List<float>();
        var indices = new List<uint>();
        var vertexMap = new Dictionary<int, int>();
        int nextIdx = 0;

        foreach (var face in source.Faces)
        {
            if (!face.IsBoundary) continue;
            if (minInner > 0 &&
                (face.PointIds[0] >= minInner || face.PointIds[1] >= minInner || face.PointIds[2] >= minInner))
                continue;

            for (int i = 0; i < 3; i++)
            {
                int gid = face.PointIds[i];
                if (!vertexMap.ContainsKey(gid))
                {
                    vertexMap[gid] = nextIdx++;
                    var p = source.Nodes[gid];
                    positions.Add(p.X); positions.Add(p.Y); positions.Add(p.Z);
                }
            }
        }

        if (positions.Count == 0) return null;

        foreach (var face in source.Faces)
        {
            if (!face.IsBoundary) continue;
            if (minInner > 0 &&
                (face.PointIds[0] >= minInner || face.PointIds[1] >= minInner || face.PointIds[2] >= minInner))
                continue;

            indices.Add((uint)vertexMap[face.PointIds[0]]);
            indices.Add((uint)vertexMap[face.PointIds[1]]);
            indices.Add((uint)vertexMap[face.PointIds[2]]);
        }

        // Smooth normals
        var posArr = positions.ToArray();
        var normals = new float[nextIdx * 3];

        for (int i = 0; i < indices.Count; i += 3)
        {
            int i0 = (int)indices[i], i1 = (int)indices[i + 1], i2 = (int)indices[i + 2];
            var p0 = new Vector3(posArr[i0 * 3], posArr[i0 * 3 + 1], posArr[i0 * 3 + 2]);
            var p1 = new Vector3(posArr[i1 * 3], posArr[i1 * 3 + 1], posArr[i1 * 3 + 2]);
            var p2 = new Vector3(posArr[i2 * 3], posArr[i2 * 3 + 1], posArr[i2 * 3 + 2]);

            var n = Vector3.Cross(p1 - p0, p2 - p0);

            normals[i0 * 3] += n.X; normals[i0 * 3 + 1] += n.Y; normals[i0 * 3 + 2] += n.Z;
            normals[i1 * 3] += n.X; normals[i1 * 3 + 1] += n.Y; normals[i1 * 3 + 2] += n.Z;
            normals[i2 * 3] += n.X; normals[i2 * 3 + 1] += n.Y; normals[i2 * 3 + 2] += n.Z;
        }

        for (int i = 0; i < nextIdx; i++)
        {
            var v = new Vector3(normals[i * 3], normals[i * 3 + 1], normals[i * 3 + 2]);
            if (v.LengthSquared() > 1e-12f)
            {
                v = Vector3.Normalize(v);
                normals[i * 3] = v.X; normals[i * 3 + 1] = v.Y; normals[i * 3 + 2] = v.Z;
            }
        }

        var geom = new Geometry { PrimitiveType = PrimitiveType.Triangles };
        geom.SetVertexAttribute(BuildInVertexAttribute.Position, 3, new List<float>(positions));
        geom.SetVertexAttribute(BuildInVertexAttribute.Normal, 3, new List<float>(normals));
        geom.SetIndices(indices);

        var mat = new Material();
        mat.SetTexture("BaseColor", Texture.CreateFromColor(color));
        return new Mesh { Geometry = geom, Material = mat };
    }

    // === Mesh: wireframe по рёбрам внешних треугольников ===
    private Mesh? CreateTetraEdges(TetrahedralMesh source, System.Drawing.Color color)
    {
        if (source.Faces.Count == 0) return null;

        int minInner = source.OriginalSurfaceVertexCount;
        var edgeSet = new HashSet<(int, int)>();
        var positions = new List<float>();

        foreach (var face in source.Faces)
        {
            if (!face.IsBoundary) continue;
            if (minInner > 0 &&
                (face.PointIds[0] >= minInner || face.PointIds[1] >= minInner || face.PointIds[2] >= minInner))
                continue;

            AddEdge(face.PointIds[0], face.PointIds[1]);
            AddEdge(face.PointIds[1], face.PointIds[2]);
            AddEdge(face.PointIds[2], face.PointIds[0]);
        }

        if (positions.Count == 0) return null;

        void AddEdge(int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            if (!edgeSet.Add(key)) return;
            var pa = source.Nodes[a]; var pb = source.Nodes[b];
            positions.Add(pa.X); positions.Add(pa.Y); positions.Add(pa.Z);
            positions.Add(pb.X); positions.Add(pb.Y); positions.Add(pb.Z);
        }

        var geom = new Geometry { PrimitiveType = PrimitiveType.Lines };
        geom.SetVertexAttribute(BuildInVertexAttribute.Position, 3, positions);

        var mat = new Material();
        mat.SetTexture("BaseColor", Texture.CreateFromColor(color));
        return new Mesh { Geometry = geom, Material = mat };
    }
}