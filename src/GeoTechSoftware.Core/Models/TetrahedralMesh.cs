using System.Numerics;

namespace GeoTechSoftware.Core.Models;

public sealed class TetrahedralMesh
{
    public Vector3[] Nodes { get; init; } = Array.Empty<Vector3>();
    public int[] Tetrahedra { get; init; } = Array.Empty<int>();
    public int TetrahedronCount => Tetrahedra.Length / 4;

    /// <summary>
    /// Количество первых узлов, пришедших из исходной поверхности (для SurfaceToTetra).
    /// 0 = обычная объёмная сетка (без фильтрации).
    /// </summary>
    public int OriginalSurfaceVertexCount { get; init; }

    public List<Edge> Edges { get; } = new();
    public List<Face> Faces { get; } = new();
    public List<TetrahedronElement> Elements { get; } = new();
    public bool TopologyBuilt { get; private set; }

    public static readonly TetrahedralMesh Empty = new();

    public void BuildTopology()
    {
        if (TopologyBuilt) return;

        Edges.Clear();
        Faces.Clear();
        Elements.Clear();

        var edgeMap = new Dictionary<(int, int), int>();
        var faceMap = new Dictionary<(int, int, int), int>();

        int tets = Tetrahedra.Length / 4;
        for (int t = 0; t < tets; t++)
        {
            int i0 = Tetrahedra[t * 4 + 0];
            int i1 = Tetrahedra[t * 4 + 1];
            int i2 = Tetrahedra[t * 4 + 2];
            int i3 = Tetrahedra[t * 4 + 3];

            var elem = new TetrahedronElement { Id = t, PointIds = new[] { i0, i1, i2, i3 } };

            elem.EdgeIds[0] = GetOrAddEdge(edgeMap, i0, i1);
            elem.EdgeIds[1] = GetOrAddEdge(edgeMap, i0, i2);
            elem.EdgeIds[2] = GetOrAddEdge(edgeMap, i0, i3);
            elem.EdgeIds[3] = GetOrAddEdge(edgeMap, i1, i2);
            elem.EdgeIds[4] = GetOrAddEdge(edgeMap, i1, i3);
            elem.EdgeIds[5] = GetOrAddEdge(edgeMap, i2, i3);

            elem.FaceIds[0] = GetOrAddFace(faceMap, i0, i1, i2, t);
            elem.FaceIds[1] = GetOrAddFace(faceMap, i0, i1, i3, t);
            elem.FaceIds[2] = GetOrAddFace(faceMap, i0, i2, i3, t);
            elem.FaceIds[3] = GetOrAddFace(faceMap, i1, i2, i3, t);

            Elements.Add(elem);
        }

        foreach (var elem in Elements)
        {
            for (int f = 0; f < 4; f++)
            {
                var face = Faces[elem.FaceIds[f]];
                elem.NeighborIds[f] = (face.LeftTetId == elem.Id) ? face.RightTetId : face.LeftTetId;
            }
        }

        TopologyBuilt = true;
    }

    public void ComputeGeometry()
    {
        for (int t = 0; t < Tetrahedra.Length / 4; t++)
        {
            var e = Elements[t];
            var p0 = Nodes[e.PointIds[0]];
            var p1 = Nodes[e.PointIds[1]];
            var p2 = Nodes[e.PointIds[2]];
            var p3 = Nodes[e.PointIds[3]];

            var a = p1 - p0;
            var b = p2 - p0;
            var c = p3 - p0;

            double det = a.X * (b.Y * c.Z - b.Z * c.Y)
                       - a.Y * (b.X * c.Z - b.Z * c.X)
                       + a.Z * (b.X * c.Y - b.Y * c.X);

            int[] order = { 0, 1, 2, 3 };
            if (det < 0)
            {
                (b, c) = (c, b);
                (order[2], order[3]) = (order[3], order[2]);
                det = -det;
            }

            e.Volume = det / 6.0;

            if (det < 1e-15)
            {
                for (int k = 0; k < 4; k++) e.Gradients[k] = Vector3.Zero;
                continue;
            }

            var r1 = Vector3.Cross(b, c) / (float)det;
            var r2 = Vector3.Cross(c, a) / (float)det;
            var r3 = Vector3.Cross(a, b) / (float)det;

            e.Gradients[order[1]] = r1;
            e.Gradients[order[2]] = r2;
            e.Gradients[order[3]] = r3;
            e.Gradients[order[0]] = -(r1 + r2 + r3);
        }
    }

    /// <summary>
    /// Laplacian-сглаживание всех узлов. Возвращает новую сетку.
    /// Закреплённые узлы (pinned[i] == true) остаются на месте — нужно,
    /// например, чтобы грани куба не «сжимались».
    /// </summary>
    public TetrahedralMesh Smooth(int iterations, float lambda = 0.3f, bool[]? pinned = null)
    {
        if (iterations <= 0) return this;

        int n = Nodes.Length;
        var adj = new List<int>[n];
        for (int i = 0; i < n; i++) adj[i] = new List<int>(6);

        for (int t = 0; t < Tetrahedra.Length; t += 4)
        {
            int i0 = Tetrahedra[t], i1 = Tetrahedra[t + 1];
            int i2 = Tetrahedra[t + 2], i3 = Tetrahedra[t + 3];
            var ids = new[] { i0, i1, i2, i3 };
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                    if (i != j) adj[ids[i]].Add(ids[j]);
        }

        var cur = (Vector3[])Nodes.Clone();
        var next = new Vector3[n];

        for (int it = 0; it < iterations; it++)
        {
            for (int i = 0; i < n; i++)
            {
                if (pinned != null && pinned[i]) { next[i] = cur[i]; continue; }
                if (adj[i].Count == 0) { next[i] = cur[i]; continue; }
                var avg = Vector3.Zero;
                foreach (var j in adj[i]) avg += cur[j];
                avg /= adj[i].Count;
                next[i] = Vector3.Lerp(cur[i], avg, lambda);
            }
            (cur, next) = (next, cur);
        }

        var smooth = new TetrahedralMesh
        {
            Nodes = cur,
            Tetrahedra = Tetrahedra,
            OriginalSurfaceVertexCount = OriginalSurfaceVertexCount
        };
        smooth.BuildTopology();
        smooth.ComputeGeometry();
        return smooth;
    }

    private int GetOrAddEdge(Dictionary<(int, int), int> map, int a, int b)
    {
        var key = a < b ? (a, b) : (b, a);
        if (map.TryGetValue(key, out int id)) return id;
        id = Edges.Count;
        Edges.Add(new Edge { Id = id, PointIds = new[] { key.Item1, key.Item2 } });
        map[key] = id;
        return id;
    }

    private int GetOrAddFace(Dictionary<(int, int, int), int> map, int a, int b, int c, int tetId)
    {
        int x = a, y = b, z = c;
        if (x > y) (x, y) = (y, x);
        if (y > z) (y, z) = (z, y);
        if (x > y) (x, y) = (y, x);
        var key = (x, y, z);

        if (map.TryGetValue(key, out int id))
        {
            var existing = Faces[id];
            if (existing.LeftTetId == -1) existing.LeftTetId = tetId;
            else if (existing.RightTetId == -1) existing.RightTetId = tetId;
            return id;
        }

        id = Faces.Count;
        Faces.Add(new Face { Id = id, PointIds = new[] { a, b, c }, LeftTetId = tetId, RightTetId = -1 });
        map[key] = id;
        return id;
    }
}