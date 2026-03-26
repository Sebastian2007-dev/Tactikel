using System.Globalization;
using System.Numerics;

namespace Xcom.Engine.Renderer.Resources;

/// <summary>
/// Lädt Wavefront OBJ-Dateien (exportiert aus Blender mit Forward=-Z, Up=Y).
/// Unterstützt triangulierte und quad-basierte Flächen, UVs und Normalen.
/// Tangenten werden pro Dreieck aus Position + UV berechnet.
/// </summary>
public static class ObjLoader
{
    /// <param name="path">Pfad zur .obj Datei.</param>
    /// <param name="centerAtOrigin">
    /// Wenn true: Mesh wird so verschoben, dass X/Z auf 0 zentriert und Y-Minimum auf 0 liegt.
    /// Nützlich für Bäume/Steine die in Blender nicht am Ursprung platziert wurden.
    /// </param>
    public static (Vertex[] Vertices, uint[] Indices) Load(string path, bool centerAtOrigin = true)
    {
        var positions = new List<Vector3>();
        var normals   = new List<Vector3>();
        var uvs       = new List<Vector2>();

        // Face-Einträge: (posIdx, uvIdx, nrmIdx) — alle 1-basiert aus OBJ
        var faceTriples = new List<(int p, int t, int n)>();

        foreach (string rawLine in File.ReadLines(path))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            ReadOnlySpan<char> span = line.AsSpan();
            if (span.StartsWith("vn "))
            {
                normals.Add(ParseVec3(span[3..]));
            }
            else if (span.StartsWith("vt "))
            {
                uvs.Add(ParseVec2(span[3..]));
            }
            else if (span.StartsWith("v "))
            {
                positions.Add(ParseVec3(span[2..]));
            }
            else if (span.StartsWith("f "))
            {
                ParseFace(span[2..], faceTriples);
            }
        }

        // Vertex-Deduplizierung via Wörterbuch
        var vertexMap = new Dictionary<(int, int, int), uint>();
        var vertices  = new List<Vertex>();
        var indices   = new List<uint>();

        for (int i = 0; i < faceTriples.Count; i++)
        {
            var key = (faceTriples[i].p, faceTriples[i].t, faceTriples[i].n);
            if (!vertexMap.TryGetValue(key, out uint idx))
            {
                idx = (uint)vertices.Count;
                vertexMap[key] = idx;

                Vector3 pos  = key.p > 0 && key.p <= positions.Count ? positions[key.p - 1] : Vector3.Zero;
                Vector2 uv   = key.t > 0 && key.t <= uvs.Count       ? FlipV(uvs[key.t - 1])  : Vector2.Zero;
                Vector3 nrm  = key.n > 0 && key.n <= normals.Count    ? normals[key.n - 1]  : Vector3.UnitY;

                vertices.Add(new Vertex(pos, nrm, uv));
            }
            indices.Add(idx);
        }

        // Tangenten aus Dreiecken berechnen
        var tangents = new Vector3[vertices.Count];
        for (int i = 0; i + 2 < indices.Count; i += 3)
        {
            int i0 = (int)indices[i], i1 = (int)indices[i + 1], i2 = (int)indices[i + 2];
            Vertex v0 = vertices[i0], v1 = vertices[i1], v2 = vertices[i2];

            Vector3 edge1  = v1.Position - v0.Position;
            Vector3 edge2  = v2.Position - v0.Position;
            Vector2 dUv1   = v1.TexCoord - v0.TexCoord;
            Vector2 dUv2   = v2.TexCoord - v0.TexCoord;

            float denom = dUv1.X * dUv2.Y - dUv2.X * dUv1.Y;
            Vector3 tangent = denom != 0f
                ? Vector3.Normalize((edge1 * dUv2.Y - edge2 * dUv1.Y) / denom)
                : Vector3.UnitX;

            tangents[i0] += tangent;
            tangents[i1] += tangent;
            tangents[i2] += tangent;
        }

        // Tangenten in Vertex-Array schreiben
        var final = vertices.ToArray();
        for (int i = 0; i < final.Length; i++)
            final[i].Tangent = tangents[i].LengthSquared() > 0.001f
                ? Vector3.Normalize(tangents[i])
                : Vector3.UnitX;

        // Normalen berechnen wenn im OBJ keine vorhanden
        if (normals.Count == 0)
            ComputeFlatNormals(final, [.. indices]);

        // Mesh zentrieren: X/Z zentriert, Y-Minimum auf 0
        if (centerAtOrigin && final.Length > 0)
            CenterMesh(final);

        return (final, [.. indices]);
    }

    // -------------------------------------------------------------------------

    private static void ParseFace(ReadOnlySpan<char> span, List<(int, int, int)> triples)
    {
        // Fläche in einzelne Vertices aufteilen, dann triangulieren (Fan)
        Span<(int p, int t, int n)> verts = stackalloc (int, int, int)[8];
        int count = 0;

        int start = 0;
        while (start <= span.Length)
        {
            int end = span[start..].IndexOf(' ');
            ReadOnlySpan<char> token = end < 0 ? span[start..] : span[start..(start + end)];
            if (token.Length > 0 && count < verts.Length)
                verts[count++] = ParseFaceVertex(token);
            if (end < 0) break;
            start += end + 1;
        }

        // Fan-Triangulierung: [0,1,2], [0,2,3], [0,3,4] ...
        for (int i = 1; i < count - 1; i++)
        {
            triples.Add(verts[0]);
            triples.Add(verts[i]);
            triples.Add(verts[i + 1]);
        }
    }

    private static (int p, int t, int n) ParseFaceVertex(ReadOnlySpan<char> token)
    {
        // Format: p, p/t, p/t/n, p//n
        int slash1 = token.IndexOf('/');
        if (slash1 < 0)
            return (ParseInt(token), 0, 0);

        int p = ParseInt(token[..slash1]);
        ReadOnlySpan<char> rest = token[(slash1 + 1)..];

        int slash2 = rest.IndexOf('/');
        if (slash2 < 0)
            return (p, ParseInt(rest), 0);

        int t = slash2 > 0 ? ParseInt(rest[..slash2]) : 0;
        int n = ParseInt(rest[(slash2 + 1)..]);
        return (p, t, n);
    }

    private static Vector3 ParseVec3(ReadOnlySpan<char> s)
    {
        Span<float> parts = stackalloc float[3];
        int idx = 0, start = 0;
        for (int i = 0; i <= s.Length && idx < 3; i++)
        {
            if (i == s.Length || s[i] == ' ')
            {
                ReadOnlySpan<char> chunk = s[start..i];
                if (chunk.Length > 0 && float.TryParse(chunk, NumberStyles.Float, CultureInfo.InvariantCulture, out float f))
                    parts[idx++] = f;
                start = i + 1;
            }
        }
        return new Vector3(parts[0], parts[1], parts[2]);
    }

    private static Vector2 ParseVec2(ReadOnlySpan<char> s)
    {
        Span<float> parts = stackalloc float[2];
        int idx = 0, start = 0;
        for (int i = 0; i <= s.Length && idx < 2; i++)
        {
            if (i == s.Length || s[i] == ' ')
            {
                ReadOnlySpan<char> chunk = s[start..i];
                if (chunk.Length > 0 && float.TryParse(chunk, NumberStyles.Float, CultureInfo.InvariantCulture, out float f))
                    parts[idx++] = f;
                start = i + 1;
            }
        }
        return new Vector2(parts[0], parts[1]);
    }

    private static int ParseInt(ReadOnlySpan<char> s)
        => int.TryParse(s, out int v) ? v : 0;

    // OBJ UV hat V=0 unten, D3D hat V=0 oben → V spiegeln
    private static Vector2 FlipV(Vector2 uv) => new(uv.X, 1f - uv.Y);

    private static void CenterMesh(Vertex[] verts)
    {
        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;

        foreach (ref readonly Vertex v in verts.AsSpan())
        {
            if (v.Position.X < minX) minX = v.Position.X;
            if (v.Position.X > maxX) maxX = v.Position.X;
            if (v.Position.Y < minY) minY = v.Position.Y;
            if (v.Position.Z < minZ) minZ = v.Position.Z;
            if (v.Position.Z > maxZ) maxZ = v.Position.Z;
        }

        var offset = new Vector3(
            -(minX + maxX) * 0.5f,   // X zentrieren
            -minY,                     // Y-Boden auf 0
            -(minZ + maxZ) * 0.5f);   // Z zentrieren

        for (int i = 0; i < verts.Length; i++)
            verts[i].Position += offset;
    }

    private static void ComputeFlatNormals(Vertex[] verts, uint[] indices)
    {
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int i0 = (int)indices[i], i1 = (int)indices[i + 1], i2 = (int)indices[i + 2];
            Vector3 n = Vector3.Normalize(Vector3.Cross(
                verts[i1].Position - verts[i0].Position,
                verts[i2].Position - verts[i0].Position));
            verts[i0].Normal += n;
            verts[i1].Normal += n;
            verts[i2].Normal += n;
        }
        for (int i = 0; i < verts.Length; i++)
            if (verts[i].Normal.LengthSquared() > 0.001f)
                verts[i].Normal = Vector3.Normalize(verts[i].Normal);
    }
}
