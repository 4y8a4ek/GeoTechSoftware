# Scripts/netgen_mesher.py
import sys
import netgen.meshing as meshing

def generate_mesh(input_stl, output_txt, maxh=0.05):
    try:
        # 1. Загружаем STL-поверхность
        mesh = meshing.ImportMesh(input_stl)

        # 2. Генерируем объемную сетку.
        #    meshsize.moderate — хороший баланс качества и скорости.
        #    Если нужна более грубая/мелкая сетка, можно использовать
        #    meshing.meshsize.coarse / fine или задать maxh вручную.
        mesh.GenerateVolumeMesh(meshing.meshsize.moderate)
        mesh.OptimizeVolumeMesh(meshing.meshsize.moderate)

        # 3. Извлекаем узлы и тетраэдры
        points = list(mesh.Points())          # список (x, y, z)
        tets = list(mesh.Elements3D())        # список тетраэдров

        # 4. Сохраняем в простой текстовый формат
        with open(output_txt, 'w') as f:
            f.write(f"{len(points)}\n")
            for p in points:
                f.write(f"{p[0]:.9f} {p[1]:.9f} {p[2]:.9f}\n")

            f.write(f"{len(tets)}\n")
            for tet in tets:
                # tet.vertices — список из 4 индексов (0-based)
                f.write(f"{tet.vertices[0]} {tet.vertices[1]} {tet.vertices[2]} {tet.vertices[3]}\n")

        print(f"SUCCESS: {len(points)} nodes, {len(tets)} tets")
        return 0
    except Exception as e:
        print(f"ERROR: {e}", file=sys.stderr)
        return 1

if __name__ == "__main__":
    if len(sys.argv) < 3:
        print("Usage: python netgen_mesher.py <input.stl> <output.txt> [maxh]", file=sys.stderr)
        sys.exit(1)

    input_stl = sys.argv[1]
    output_txt = sys.argv[2]
    maxh = float(sys.argv[3]) if len(sys.argv) > 3 else 0.05

    sys.exit(generate_mesh(input_stl, output_txt, maxh))