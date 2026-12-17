using System;

namespace AmmoOverhaul
{
    /// <summary>
    /// A War Thunder table (datamine gamedata/damage_model: slope_effect.blkx, ricochet.blkx): rows by calibre / plate
    /// thickness, each a value by impact angle FROM THE NORMAL (the files measure from the surface; converted).
    /// Interpolated linearly in angle, then between rows; outside the rows the nearest row is used.
    /// </summary>
    internal sealed class WtTable
    {
        private readonly float[] dt;
        private readonly float[][] angle, value;

        internal WtTable(float[] dt, float[][] angle, float[][] value) { this.dt = dt; this.angle = angle; this.value = value; }

        private static float Row(float[] a, float[] v, float th)
        {
            if (th <= a[0]) return v[0];
            for (int i = 1; i < a.Length; i++)
                if (th <= a[i]) return a[i] > a[i - 1] ? v[i - 1] + (v[i] - v[i - 1]) * (th - a[i - 1]) / (a[i] - a[i - 1]) : v[i];
            return v[^1];
        }

        internal float At(float angleFromNormalDeg, float calibreOverThickness)
        {
            float th = Math.Clamp(angleFromNormalDeg, 0f, 90f), r = float.IsFinite(calibreOverThickness) ? calibreOverThickness : 1f;
            if (dt.Length == 1 || r <= dt[0]) return Row(angle[0], value[0], th);
            for (int i = 1; i < dt.Length; i++)
                if (r <= dt[i])
                {
                    float a = Row(angle[i - 1], value[i - 1], th), b = Row(angle[i], value[i], th);
                    return a + (b - a) * (r - dt[i - 1]) / (dt[i] - dt[i - 1]);
                }
            return Row(angle[^1], value[^1], th);
        }
    }

    /// <summary>The tables, generated from the datamine files (values unchanged).</summary>
    internal static class WtTables
    {
        internal static readonly WtTable Slope_ap = new WtTable(new[] { 0.5f, 1f, 1.33f, 1.5f, 2f, 2.5f },
            new float[][] { new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f } },
            new float[][] { new[] { 1f, 1f, 1.02f, 1.07f, 1.13f, 1.24f, 1.39f, 1.6f, 1.73f, 1.94f, 2.16f, 2.37f, 2.96f, 3.59f, 17.36f, 28.94f, 49.54f, 84f, 84f },
                new[] { 1f, 1f, 1f, 1f, 1.03f, 1.11f, 1.21f, 1.37f, 1.6f, 1.79f, 1.98f, 2.17f, 2.69f, 3.25f, 8.64f, 13.75f, 21.8f, 34.4f, 34.4f },
                new[] { 1f, 1f, 1f, 1f, 1f, 1.06f, 1.15f, 1.29f, 1.56f, 1.74f, 1.92f, 2.1f, 2.61f, 3.15f, 6.47f, 10.09f, 15.57f, 23.8f, 23.8f },
                new[] { 1f, 1f, 1f, 1f, 1f, 1.04f, 1.12f, 1.25f, 1.52f, 1.7f, 1.87f, 2.05f, 2.54f, 3.06f, 5.78f, 8.94f, 13.63f, 20.6f, 20f },
                new[] { 1f, 1f, 1f, 1f, 1f, 1f, 1.06f, 1.17f, 1.48f, 1.65f, 1.81f, 1.98f, 2.45f, 2.95f, 4.3f, 6.53f, 9.65f, 14.13f, 20f },
                new[] { 1f, 1f, 1f, 1f, 1f, 1f, 1.01f, 1.12f, 1.42f, 1.58f, 1.73f, 1.89f, 2.33f, 2.8f, 3.44f, 5.13f, 7.42f, 10.6f, 20f } });

        internal static readonly WtTable Slope_apc = new WtTable(new[] { 0.5f, 1f, 1.33f, 1.5f, 2f, 2.5f },
            new float[][] { new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f } },
            new float[][] { new[] { 1f, 1f, 1.04f, 1.07f, 1.13f, 1.21f, 1.32f, 1.49f, 1.72f, 2.01f, 2.42f, 3f, 3.64f, 5.05f, 6.46f, 8.79f, 12.06f, 17.57f, 17.57f },
                new[] { 1f, 1f, 1.02f, 1.05f, 1.1f, 1.17f, 1.26f, 1.39f, 1.56f, 1.79f, 2.1f, 2.53f, 3.07f, 4f, 5.08f, 6.74f, 9.05f, 12.82f, 12.82f },
                new[] { 1f, 1f, 1.01f, 1.04f, 1.08f, 1.15f, 1.24f, 1.35f, 1.5f, 1.7f, 1.98f, 2.36f, 2.87f, 3.63f, 4.59f, 6.04f, 8.04f, 11.24f, 11.24f },
                new[] { 1f, 1f, 1.01f, 1.03f, 1.08f, 1.14f, 1.23f, 1.33f, 1.47f, 1.67f, 1.94f, 2.3f, 2.79f, 3.5f, 4.41f, 5.78f, 7.67f, 10.68f, 10.68f },
                new[] { 1f, 1f, 1f, 1.02f, 1.06f, 1.13f, 1.21f, 1.29f, 1.42f, 1.59f, 1.82f, 2.14f, 2.59f, 3.17f, 3.99f, 5.17f, 6.8f, 9.35f, 9.35f },
                new[] { 1f, 1f, 1f, 1.02f, 1.05f, 1.11f, 1.19f, 1.27f, 1.37f, 1.54f, 1.74f, 2.03f, 2.46f, 2.94f, 3.69f, 4.74f, 6.2f, 8.44f, 8.44f } });

        internal static readonly WtTable Slope_apcr = new WtTable(new[] { 0.5f, 1f },
            new float[][] { new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f }, new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f } },
            new float[][] { new[] { 1f, 1.02f, 1.04f, 1.08f, 1.13f, 1.2f, 1.35f, 1.55f, 1.77f, 2.3f, 2.9f, 3.4f, 4.5f, 7.4f, 11f, 14f, 16f, 17f, 20f },
                new[] { 1f, 1.02f, 1.04f, 1.08f, 1.13f, 1.2f, 1.3f, 1.5f, 1.76f, 2.25f, 2.85f, 3.3f, 4.3f, 7f, 10f, 13.2f, 15f, 17f, 20f } });

        internal static readonly WtTable Slope_apds = new WtTable(new[] { 1f },
            new float[][] { new[] { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 50f, 55f, 60f, 65f, 70f, 75f, 80f, 85f, 90f } },
            new float[][] { new[] { 1f, 1.01f, 1.02f, 1.03f, 1.05f, 1.06f, 1.09f, 1.12f, 1.18f, 1.31f, 1.64f, 2.1f, 2.62f, 3.32f, 4.48f, 6.13f, 10.36f, 30f, 50f } });

        internal static readonly WtTable Ricochet_ap = new WtTable(new[] { 1f, 1.3f, 1.5f, 1.65f, 3f, 6f },
            new float[][] { new[] { 0f, 47f, 49f, 50f, 60f, 65f, 90f }, new[] { 0f, 48f, 49f, 50f, 60f, 66f, 90f }, new[] { 0f, 48f, 49f, 50f, 60f, 67f, 68f, 90f }, new[] { 0f, 66f, 67f, 68f, 73f, 75f, 90f }, new[] { 0f, 69f, 70f, 73f, 75f, 80f, 90f }, new[] { 0f, 69f, 72f, 75f, 78f, 82f, 90f } },
            new float[][] { new[] { 0f, 0f, 0.005f, 0.3f, 0.5f, 1f, 1f },
                new[] { 0f, 0f, 0.002f, 0.2f, 0.4f, 1f, 1f },
                new[] { 0f, 0f, 0.001f, 0.1f, 0.3f, 0.5f, 1f, 1f },
                new[] { 0f, 0f, 0.1f, 0.5f, 0.9f, 1f, 1f },
                new[] { 0f, 0f, 0.1f, 0.5f, 0.9f, 1f, 1f },
                new[] { 0f, 0f, 0.1f, 0.5f, 0.9f, 1f, 1f } });

        internal static readonly WtTable Ricochet_apbc = new WtTable(new[] { 0.9f, 1f, 1.3f, 1.5f, 1.65f, 3f, 6f },
            new float[][] { new[] { 0f, 48f, 49f, 50f, 60f, 62f, 65f, 71f, 90f }, new[] { 0f, 48f, 49f, 50f, 60f, 62f, 67f, 71f, 90f }, new[] { 0f, 48f, 49f, 52f, 60f, 62f, 67f, 71f, 90f }, new[] { 0f, 50f, 52f, 53f, 60f, 63f, 67f, 71f, 90f }, new[] { 0f, 67f, 69f, 72f, 77f, 90f }, new[] { 0f, 70f, 73f, 74f, 80f, 90f }, new[] { 0f, 75f, 76f, 80f, 83f, 90f } },
            new float[][] { new[] { 0f, 0f, 0.005f, 0.05f, 0.4f, 0.55f, 0.95f, 1f, 1f },
                new[] { 0f, 0f, 0.005f, 0.05f, 0.35f, 0.37f, 0.9f, 1f, 1f },
                new[] { 0f, 0f, 0.002f, 0.05f, 0.3f, 0.35f, 0.87f, 1f, 1f },
                new[] { 0f, 0f, 0f, 0.02f, 0.15f, 0.2f, 0.4f, 1f, 1f },
                new[] { 0f, 0f, 0.1f, 0.5f, 1f, 1f },
                new[] { 0f, 0f, 0.1f, 0.5f, 1f, 1f },
                new[] { 0f, 0f, 0.1f, 0.5f, 1f, 1f } });

        internal static readonly WtTable Ricochet_apcr = new WtTable(new[] { 0.5f, 1f },
            new float[][] { new[] { 74f, 75f, 76f, 90f }, new[] { 66f, 70f, 72f, 90f } },
            new float[][] { new[] { 0f, 0.05f, 1f, 1f },
                new[] { 0f, 0.5f, 1f, 1f } });

        internal static readonly WtTable Ricochet_apds = new WtTable(new[] { 0.5f, 1f, 1.5f },
            new float[][] { new[] { 0f, 70f, 71f, 76f, 90f }, new[] { 0f, 75f, 76f, 80f, 90f }, new[] { 0f, 79f, 80f, 83f, 90f } },
            new float[][] { new[] { 0f, 0f, 0.5f, 1f, 1f },
                new[] { 0f, 0f, 0.1f, 1f, 1f },
                new[] { 0f, 0f, 0.1f, 1f, 1f } });

        internal static readonly WtTable Ricochet_apds_fs_long = new WtTable(new[] { 1f, 2f, 2.5f },
            new float[][] { new[] { 0f, 78f, 80f, 81f, 90f }, new[] { 0f, 78f, 80f, 81f, 90f }, new[] { 0f, 83f, 84f, 85f, 90f } },
            new float[][] { new[] { 0f, 0f, 0.5f, 1f, 1f },
                new[] { 0f, 0f, 0.5f, 1f, 1f },
                new[] { 0f, 0f, 0.5f, 1f, 1f } });

        internal static readonly WtTable Ricochet_he = new WtTable(new[] { 1f },
            new float[][] { new[] { 0f, 79f, 80f, 81f, 90f } },
            new float[][] { new[] { 0f, 0f, 0.5f, 1f, 1f } });
    }
}