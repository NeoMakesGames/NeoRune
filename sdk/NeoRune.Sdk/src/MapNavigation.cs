using System.Collections.Generic;
using UE.CoreUObject;

namespace NeoRune
{
    /// <summary>Bounded breadth-first routes through map-authored bidirectional navigation edges.</summary>
    [NeoRuneExperimental("Authored maps and rooms haven't passed in-game testing.")]
    public static class MapNavigation
    {
        public static FVector Next(ModMap map, FVector from, FVector target)
        {
            var data = map.Data;
            if (data == null || data.NavNodes.Count == 0) return target;
            int start = Nearest(map, from); int end = Nearest(map, target);
            if (start == end) return target;
            var parents = new List<int>(); var queue = new List<int>();
            for (int i = 0; i < data.NavNodes.Count; i++) parents.Add(-2);
            parents[start] = -1; queue.Add(start);
            int read = 0;
            while (read < queue.Count && parents[end] == -2)
            {
                int node = queue[read]; read++;
                for (int e = 0; e + 1 < data.NavEdges.Count; e += 2)
                {
                    int a = data.NavEdges[e]; int b = data.NavEdges[e + 1];
                    if (a < 0 || b < 0 || a >= parents.Count || b >= parents.Count) continue;
                    int next = a == node ? b : b == node ? a : -1;
                    if (next >= 0 && parents[next] == -2) { parents[next] = node; queue.Add(next); }
                }
            }
            if (parents[end] == -2) return from;
            int step = end;
            while (parents[step] >= 0 && parents[step] != start) step = parents[step];
            var point = map.ToWorld(data.NavNodes[step]);
            return point;
        }
        static int Nearest(ModMap map, FVector point)
        {
            int best = 0; double distance = 100000000;
            if (map.Data == null) return best;
            for (int i = 0; i < map.Data.NavNodes.Count; i++)
            {
                double d = CombatWire.Distance(map.ToWorld(map.Data.NavNodes[i]), point);
                if (d < distance) { best = i; distance = d; }
            }
            return best;
        }
    }
}
