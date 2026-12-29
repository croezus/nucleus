using System;
using System.IO;
using System.IO.Compression;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;

namespace Nucleus.Tests
{
    /// <summary>
    /// The player's low flight in front of a bot (20261225_192316, Tacview, s of the trace, x, z, altitude, every 0.5 s) and the ground there: a cut
    /// of the mod's terrain map, 100 m cells, whole metres.
    /// </summary>
    internal static class LowFightRecording
    {
        private const int Width = 112, Height = 136;
        private const double OriginX = -18660.0, OriginZ = -10060.0;

        public static readonly TerrainGrid Grid = Load();

        public static float Ground(Vec3 p) => Grid.SampleHeight(p.X, p.Z);

        public static Vec3 Player(float t) => At(PlayerPath, t);

        public static Vec3 Bot(float t) => At(BotPath, t);

        public static Vec3 BotVelocity(float t) => (Bot(t + 0.25f) - Bot(t - 0.25f)) * 2f;

        internal static Vec3 At(float[,] track, float t)
        {
            int n = track.GetLength(0);
            int i = Math.Max(1, Math.Min(n - 3, (int)((t - track[0, 0]) * 2f)));
            float u = (t - track[i, 0]) * 2f;
            Vec3 P(int k) => new Vec3(track[k, 1], track[k, 3], track[k, 2]);
            Vec3 a = P(i - 1), b = P(i), c = P(i + 1), d = P(i + 2);
            // Catmull-Rom
            return (b * 2f + (c - a) * u + (a * 2f - b * 5f + c * 4f - d) * (u * u) + (b * 3f - a - c * 3f + d) * (u * u * u)) * 0.5f;
        }

        private static TerrainGrid Load()
        {
            var heights = new ushort[Width * Height];
            using (var s = new BinaryReader(new DeflateStream(new MemoryStream(Convert.FromBase64String(Packed)), CompressionMode.Decompress)))
            {
                for (int z = 0; z < Height; z++)
                {
                    int h = 0;
                    for (int x = 0; x < Width; x++)
                    {
                        h += s.ReadInt16();
                        heights[z * Width + x] = TerrainGrid.EncodeHeight(h);
                    }
                }
            }
            return new TerrainGrid("cut of Terrain1", OriginX, OriginZ, 100f, Width, Height, heights);
        }

        private static readonly float[,] PlayerPath =
        {
            { 60.0f, -14682f, 2416f, 349f }, { 60.5f, -14818f, 2364f, 344f }, { 61.0f, -14954f, 2310f, 336f }, { 61.5f, -15087f, 2256f, 327f },
            { 62.0f, -15220f, 2202f, 315f }, { 62.5f, -15355f, 2146f, 300f }, { 63.0f, -15488f, 2092f, 283f }, { 63.5f, -15624f, 2036f, 264f },
            { 64.0f, -15757f, 1973f, 242f }, { 64.5f, -15885f, 1904f, 217f }, { 65.0f, -16006f, 1822f, 192f }, { 65.5f, -16118f, 1724f, 169f },
            { 66.0f, -16213f, 1613f, 155f }, { 66.5f, -16300f, 1494f, 147f }, { 67.0f, -16380f, 1367f, 144f }, { 67.5f, -16451f, 1237f, 145f },
            { 68.0f, -16517f, 1102f, 148f }, { 68.5f, -16580f, 965f, 149f }, { 69.0f, -16642f, 828f, 148f }, { 69.5f, -16704f, 689f, 145f },
            { 70.0f, -16760f, 549f, 142f }, { 70.5f, -16806f, 405f, 143f }, { 71.0f, -16848f, 259f, 146f }, { 71.5f, -16890f, 110f, 146f },
            { 72.0f, -16934f, -37f, 139f }, { 72.5f, -16979f, -184f, 129f }, { 73.0f, -17022f, -334f, 121f }, { 73.5f, -17063f, -486f, 118f },
            { 74.0f, -17102f, -637f, 124f }, { 74.5f, -17143f, -791f, 127f }, { 75.0f, -17181f, -945f, 129f }, { 75.5f, -17217f, -1100f, 133f },
            { 76.0f, -17252f, -1256f, 136f }, { 76.5f, -17283f, -1416f, 140f }, { 77.0f, -17310f, -1576f, 148f }, { 77.5f, -17337f, -1733f, 159f },
            { 78.0f, -17366f, -1892f, 181f }, { 78.5f, -17396f, -2048f, 213f }, { 79.0f, -17426f, -2203f, 251f }, { 79.5f, -17455f, -2357f, 289f },
            { 80.0f, -17480f, -2514f, 321f }, { 80.5f, -17501f, -2675f, 339f }, { 81.0f, -17519f, -2832f, 336f }, { 81.5f, -17538f, -2990f, 312f },
            { 82.0f, -17555f, -3143f, 272f }, { 82.5f, -17564f, -3295f, 228f }, { 83.0f, -17574f, -3445f, 193f }, { 83.5f, -17584f, -3600f, 160f },
            { 84.0f, -17597f, -3758f, 127f }, { 84.5f, -17615f, -3915f, 106f }, { 85.0f, -17632f, -4072f, 100f }, { 85.5f, -17646f, -4231f, 109f },
            { 86.0f, -17659f, -4391f, 127f }, { 86.5f, -17666f, -4550f, 144f }, { 87.0f, -17663f, -4711f, 149f }, { 87.5f, -17644f, -4870f, 142f },
            { 88.0f, -17607f, -5024f, 126f }, { 88.5f, -17552f, -5173f, 108f }, { 89.0f, -17492f, -5321f, 100f }, { 89.5f, -17433f, -5469f, 102f },
            { 90.0f, -17372f, -5617f, 103f }, { 90.5f, -17310f, -5759f, 101f }, { 91.0f, -17245f, -5907f, 99f }, { 91.5f, -17181f, -6056f, 100f },
            { 92.0f, -17119f, -6206f, 95f }, { 92.5f, -17059f, -6354f, 87f }, { 93.0f, -17002f, -6506f, 79f }, { 93.5f, -16949f, -6661f, 82f },
            { 94.0f, -16891f, -6809f, 94f }, { 94.5f, -16826f, -6955f, 116f }, { 95.0f, -16759f, -7100f, 136f }, { 95.5f, -16693f, -7245f, 155f },
            { 96.0f, -16624f, -7394f, 167f }, { 96.5f, -16557f, -7541f, 180f }, { 97.0f, -16486f, -7686f, 193f }, { 97.5f, -16412f, -7826f, 201f },
            { 98.0f, -16336f, -7968f, 206f }, { 98.5f, -16260f, -8111f, 208f }, { 99.0f, -16180f, -8256f, 209f }, { 99.5f, -16096f, -8396f, 204f },
            { 100.0f, -16002f, -8529f, 185f }, { 100.5f, -15894f, -8650f, 155f }, { 101.0f, -15777f, -8756f, 122f }, { 101.5f, -15648f, -8850f, 97f },
            { 102.0f, -15508f, -8930f, 82f }, { 102.5f, -15359f, -8992f, 74f }, { 103.0f, -15201f, -9033f, 67f }, { 103.5f, -15042f, -9053f, 62f },
            { 104.0f, -14882f, -9051f, 59f }, { 104.5f, -14725f, -9028f, 57f }, { 105.0f, -14573f, -8984f, 54f }, { 105.5f, -14427f, -8919f, 52f },
            { 106.0f, -14292f, -8835f, 50f }, { 106.5f, -14173f, -8734f, 49f }, { 107.0f, -14067f, -8619f, 49f }, { 107.5f, -13964f, -8498f, 52f },
            { 108.0f, -13863f, -8377f, 54f }, { 108.5f, -13758f, -8255f, 58f }, { 109.0f, -13655f, -8140f, 69f }, { 109.5f, -13544f, -8025f, 92f },
            { 110.0f, -13435f, -7912f, 121f }, { 110.5f, -13329f, -7797f, 146f }, { 111.0f, -13223f, -7676f, 159f }, { 111.5f, -13126f, -7552f, 160f },
            { 112.0f, -13032f, -7423f, 160f }, { 112.5f, -12938f, -7291f, 164f }, { 113.0f, -12845f, -7158f, 168f }, { 113.5f, -12751f, -7027f, 167f },
            { 114.0f, -12658f, -6894f, 164f }, { 114.5f, -12566f, -6759f, 158f }, { 115.0f, -12484f, -6615f, 149f }, { 115.5f, -12420f, -6465f, 137f },
            { 116.0f, -12376f, -6309f, 125f }, { 116.5f, -12353f, -6148f, 115f }, { 117.0f, -12348f, -5986f, 111f }, { 117.5f, -12347f, -5823f, 113f },
            { 118.0f, -12346f, -5664f, 125f }, { 118.5f, -12343f, -5501f, 148f }, { 119.0f, -12343f, -5341f, 174f }, { 119.5f, -12345f, -5180f, 197f },
            { 120.0f, -12349f, -5017f, 213f }, { 120.5f, -12357f, -4855f, 216f }, { 121.0f, -12374f, -4694f, 209f }, { 121.5f, -12394f, -4532f, 204f },
            { 122.0f, -12414f, -4369f, 201f }, { 122.5f, -12434f, -4205f, 208f }, { 123.0f, -12457f, -4043f, 218f }, { 123.5f, -12483f, -3882f, 217f },
            { 124.0f, -12513f, -3722f, 201f }, { 124.5f, -12551f, -3564f, 182f }, { 125.0f, -12598f, -3407f, 168f }, { 125.5f, -12661f, -3256f, 159f },
            { 126.0f, -12741f, -3115f, 153f }, { 126.5f, -12839f, -2985f, 149f }, { 127.0f, -12953f, -2870f, 144f }, { 127.5f, -13080f, -2772f, 137f },
            { 128.0f, -13210f, -2684f, 133f }, { 128.5f, -13343f, -2589f, 127f }, { 129.0f, -13474f, -2494f, 116f }, { 129.5f, -13604f, -2395f, 114f },
            { 130.0f, -13731f, -2295f, 127f }, { 130.5f, -13859f, -2196f, 141f }, { 131.0f, -13989f, -2101f, 154f }, { 131.5f, -14125f, -2013f, 162f },
            { 132.0f, -14267f, -1939f, 168f }, { 132.5f, -14414f, -1870f, 179f }, { 133.0f, -14560f, -1798f, 191f }, { 133.5f, -14702f, -1722f, 202f },
            { 134.0f, -14843f, -1640f, 211f }, { 134.5f, -14985f, -1555f, 217f }, { 135.0f, -15125f, -1470f, 223f }, { 135.5f, -15265f, -1388f, 232f },
        };

        private static readonly float[,] BotPath =
        {
            { 60.0f, -12853f, 2375f, 828f }, { 60.5f, -13012f, 2359f, 839f }, { 61.0f, -13173f, 2348f, 840f }, { 61.5f, -13333f, 2339f, 828f },
            { 62.0f, -13493f, 2333f, 810f }, { 62.5f, -13656f, 2327f, 791f }, { 63.0f, -13815f, 2313f, 771f }, { 63.5f, -13975f, 2289f, 743f },
            { 64.0f, -14133f, 2256f, 715f }, { 64.5f, -14288f, 2214f, 685f }, { 65.0f, -14441f, 2164f, 655f }, { 65.5f, -14594f, 2105f, 623f },
            { 66.0f, -14742f, 2039f, 589f }, { 66.5f, -14889f, 1966f, 556f }, { 67.0f, -15034f, 1883f, 523f }, { 67.5f, -15173f, 1792f, 492f },
            { 68.0f, -15309f, 1694f, 463f }, { 68.5f, -15445f, 1594f, 434f }, { 69.0f, -15582f, 1497f, 407f }, { 69.5f, -15717f, 1395f, 383f },
            { 70.0f, -15845f, 1287f, 359f }, { 70.5f, -15972f, 1177f, 334f }, { 71.0f, -16097f, 1067f, 311f }, { 71.5f, -16217f, 949f, 290f },
            { 72.0f, -16327f, 825f, 273f }, { 72.5f, -16435f, 702f, 262f }, { 73.0f, -16537f, 573f, 252f }, { 73.5f, -16628f, 437f, 239f },
            { 74.0f, -16708f, 296f, 226f }, { 74.5f, -16781f, 149f, 215f }, { 75.0f, -16846f, -1f, 206f }, { 75.5f, -16903f, -153f, 200f },
            { 76.0f, -16954f, -306f, 195f }, { 76.5f, -17002f, -464f, 192f }, { 77.0f, -17045f, -622f, 190f }, { 77.5f, -17087f, -778f, 189f },
            { 78.0f, -17129f, -937f, 189f }, { 78.5f, -17169f, -1097f, 191f }, { 79.0f, -17207f, -1257f, 202f }, { 79.5f, -17242f, -1417f, 219f },
            { 80.0f, -17277f, -1576f, 242f }, { 80.5f, -17311f, -1738f, 268f }, { 81.0f, -17339f, -1895f, 294f }, { 81.5f, -17372f, -2055f, 323f },
            { 82.0f, -17406f, -2212f, 349f }, { 82.5f, -17434f, -2369f, 373f }, { 83.0f, -17456f, -2523f, 393f }, { 83.5f, -17477f, -2680f, 410f },
            { 84.0f, -17499f, -2840f, 428f }, { 84.5f, -17521f, -2997f, 442f }, { 85.0f, -17543f, -3153f, 451f }, { 85.5f, -17564f, -3314f, 455f },
            { 86.0f, -17587f, -3476f, 453f }, { 86.5f, -17608f, -3639f, 447f }, { 87.0f, -17627f, -3802f, 436f }, { 87.5f, -17636f, -3965f, 417f },
            { 88.0f, -17636f, -4128f, 393f }, { 88.5f, -17629f, -4290f, 363f }, { 89.0f, -17614f, -4452f, 330f }, { 89.5f, -17593f, -4612f, 303f },
            { 90.0f, -17563f, -4771f, 280f }, { 90.5f, -17525f, -4922f, 258f }, { 91.0f, -17483f, -5078f, 239f }, { 91.5f, -17436f, -5233f, 223f },
            { 92.0f, -17385f, -5386f, 211f }, { 92.5f, -17336f, -5538f, 201f }, { 93.0f, -17285f, -5690f, 194f }, { 93.5f, -17231f, -5842f, 187f },
            { 94.0f, -17178f, -5991f, 182f }, { 94.5f, -17124f, -6142f, 178f }, { 95.0f, -17071f, -6293f, 172f }, { 95.5f, -17019f, -6444f, 172f },
            { 96.0f, -16961f, -6596f, 175f }, { 96.5f, -16902f, -6745f, 177f }, { 97.0f, -16842f, -6895f, 177f }, { 97.5f, -16780f, -7041f, 176f },
            { 98.0f, -16715f, -7188f, 176f }, { 98.5f, -16647f, -7335f, 179f }, { 99.0f, -16575f, -7481f, 183f }, { 99.5f, -16502f, -7624f, 189f },
            { 100.0f, -16428f, -7768f, 197f }, { 100.5f, -16352f, -7912f, 207f }, { 101.0f, -16278f, -8053f, 218f }, { 101.5f, -16201f, -8192f, 227f },
            { 102.0f, -16121f, -8331f, 232f }, { 102.5f, -16036f, -8468f, 239f }, { 103.0f, -15942f, -8601f, 248f }, { 103.5f, -15837f, -8723f, 252f },
            { 104.0f, -15720f, -8834f, 251f }, { 104.5f, -15593f, -8931f, 245f }, { 105.0f, -15455f, -9012f, 234f }, { 105.5f, -15308f, -9075f, 218f },
            { 106.0f, -15154f, -9117f, 199f }, { 106.5f, -14998f, -9137f, 180f }, { 107.0f, -14842f, -9136f, 162f }, { 107.5f, -14685f, -9113f, 145f },
            { 108.0f, -14534f, -9070f, 130f }, { 108.5f, -14390f, -9004f, 117f }, { 109.0f, -14257f, -8927f, 110f }, { 109.5f, -14123f, -8839f, 113f },
            { 110.0f, -14000f, -8741f, 117f }, { 110.5f, -13887f, -8631f, 122f }, { 111.0f, -13779f, -8513f, 128f }, { 111.5f, -13677f, -8392f, 134f },
            { 112.0f, -13577f, -8267f, 141f }, { 112.5f, -13477f, -8138f, 147f }, { 113.0f, -13381f, -8008f, 153f }, { 113.5f, -13288f, -7876f, 160f },
            { 114.0f, -13195f, -7743f, 167f }, { 114.5f, -13103f, -7608f, 172f }, { 115.0f, -13010f, -7470f, 176f }, { 115.5f, -12921f, -7333f, 178f },
            { 116.0f, -12831f, -7195f, 175f }, { 116.5f, -12739f, -7059f, 174f }, { 117.0f, -12647f, -6922f, 178f }, { 117.5f, -12562f, -6780f, 177f },
            { 118.0f, -12489f, -6636f, 175f }, { 118.5f, -12429f, -6481f, 174f }, { 119.0f, -12386f, -6322f, 174f }, { 119.5f, -12357f, -6160f, 176f },
            { 120.0f, -12340f, -5995f, 181f }, { 120.5f, -12331f, -5830f, 186f }, { 121.0f, -12329f, -5665f, 191f }, { 121.5f, -12329f, -5499f, 196f },
            { 122.0f, -12331f, -5333f, 201f }, { 122.5f, -12342f, -5167f, 208f }, { 123.0f, -12356f, -5002f, 218f }, { 123.5f, -12372f, -4838f, 230f },
            { 124.0f, -12390f, -4674f, 242f }, { 124.5f, -12409f, -4508f, 249f }, { 125.0f, -12429f, -4342f, 253f }, { 125.5f, -12453f, -4177f, 254f },
            { 126.0f, -12476f, -4011f, 253f }, { 126.5f, -12497f, -3845f, 247f }, { 127.0f, -12521f, -3680f, 241f }, { 127.5f, -12546f, -3515f, 237f },
            { 128.0f, -12574f, -3356f, 234f }, { 128.5f, -12617f, -3196f, 227f }, { 129.0f, -12675f, -3043f, 222f }, { 129.5f, -12750f, -2897f, 220f },
            { 130.0f, -12841f, -2763f, 214f }, { 130.5f, -12948f, -2642f, 205f }, { 131.0f, -13069f, -2535f, 197f }, { 131.5f, -13199f, -2438f, 190f },
            { 132.0f, -13335f, -2351f, 185f }, { 132.5f, -13480f, -2271f, 181f }, { 133.0f, -13627f, -2197f, 180f }, { 133.5f, -13775f, -2124f, 183f },
            { 134.0f, -13923f, -2051f, 187f }, { 134.5f, -14075f, -1977f, 191f }, { 135.0f, -14225f, -1904f, 196f }, { 135.5f, -14373f, -1829f, 201f },
        };

        private const string Packed =
              "7Z1JjFxZdp7viymHyHnOZHJmssiaq6ta1a0eJQGSDC9sWIZhCAYEeK+NAS+88Mbw2htvvPLCCxswBFm2bEktS92tVne55irWRBbnJJM5z2NkZERc//93XyRZE4uCvZAEMcBkZAzv3XPP"
            + "/J9zLkP4uz9/9+fv/vxN+JPp0YqFUAnN2Iyt+LeHslJoxI5Q1r8Hoq8c6rH2t4i67tARCuLZgJ7NxZKo3IhHfyPo+40n+ExX6AsjoUeci3E83ItlUXonHsa/znpU1N8YG0+0xooeXeFE"
            + "GBJdQ2E91uNyvC1a//rSV5S0FUThD8OfPOEqu8JAeDqMhWrYjw/iR3Fd9BXCX08LU4C+LHh9jfikGjgYpsPFMBFWRd1s3I37sV/f3/3/yMeS5KQUtuP/q2wWcupKktAn5UBn6A+nw6Uw"
            + "E+7HLcnn+7IvU7KiC1+ph97Fv4oNKuseZa1r7wkss3Xry+9pumLM8GQ/CG888e6XZGPOhHPhpCR0M16TfclE76pkdTV+ufz7TvW/go/shr6W9q32tRRWdOUvo9r7E9CaAvzzOp5UpgfD"
            + "qfCUJHRAFuZ2XJIVHRF9b8bNL9CQyZsUg/WzEZ+EQq/F/qesdTeiv9PUz+aXfq8jHMaKfu7EL17Ffsvxh6Uy43plffJJ/3RI917QY0LPb8u+WFvmRd2bcS9+XtIe0nekdVpGksQEvfp5"
            + "mS2Kb15b2ukYk84cQaG/+ej+lPRZx09F+ar6F+6a+OW4qin6vhde1xp7nlg7qqFX/Dupv+fCWlxUNNMUdbfiX8SNWAwPd9s2ogx9kTslaQlQF0Tx52WvU4+KpDMLNX22M9hixZjiP2tS"
            + "MyZ9CrnOdYvCqqzQwecko8idi+zgUbQHLMnqjz2hdenRJyckoxOi7ox+W9AuHsm6/CJ+EJPO7MUCkub7JO9q+lqxre1JM+pI30N+lOHfkKS+KMtypJ1aZN2teCbcUTSxmPMze0TH7I3X"
            + "42c5aHrKuYQf6jpeh1dy+gn5NxQui3OndeVB8XBEa2nE7fhj8W8b6u7JX5RyOkr6jH3PVi5hBV4tEpNbu47yFRdZj2VqnL2rxxVss9+NxEpF3XlOv43r04s5FwthVHeYj+Z2W0sLSEhJ"
            + "ejEi2TrQqz8Mb0pPy5K5r7fFlp4g6zIj/3BOvBvUbg9KQt4U/3rCtbgjG3pTK+vWCs2tHn22ER0HtHL6evX5jnBXO9tgTX69iM6ZFyNax5Q+s6RdWkc6kyw+attfDu/EAparHk/pDp/A"
            + "pSaSHImIzfMO0b6qd/zNTu3ZqB5fz7kJ0eO96wmT4Xmtplex2inpyVtxRNbsHfn4tfiJaD0prkaypxnF3wfxvdi2bCd0jRivIJtNVmT6LJsdutop7Z8f64ob7sdHKeuR123IVgetYDN6"
            + "p31H7+816X7aJ0tDCc1r6l/b9EL4hrhX1CrGv1b/ypLJM4pchvT9VrSNGtFenw3ndbWPonf+Dd19Pr6unb8QHA0d6voz0s978V1JyJjuV9W+9MnivS/eJY1M9tvXKoq6Tv1bEU03RF1N"
            + "UvDQo74U3lOUtBlDbp+Kkp+KntVF8zaWOOobaU87g3fvhL7tLKcW7U2ffQL70iMen9ffYemdrcCIaB0SzQPhSuzV7l/XTl6Vv1+KL+OdrfXlcEs+8n7sCy/qWQfcuaXPJNpibnPKuuqE"
            + "rj8gGe3Qiu5qj0bCir7XQhY/K6cFVhK0jiL27VPtlqXzEP51aNcP9f0JUXlG1B5pn7a0NxNPYFt83Ul9fxoN7NEdukTrULip645La2bjvHi1LPpGxKVDYtIbWu0t7eQr4m0gX1yVDLew"
            + "B4m+AhZmRJrZI+rH9fu29mhc8d898aaoOzT17y602eIUtaeDxDi9+sZdIsMNve8Ioqw1nZZ2rMRJfSbZo4p+r6KXj/9Tlfac1z6cFI1jonRcv4/Dw1nd4ZzWsyvr8qZofEHyUBa9W1rX"
            + "24rh1rV/L2gn92Rr7sSP9XvbY7WQqaKkdlKPHuxopz65qB1ZEmfWoi3OsFZ4XWvMFK348xPSi1HpgKVmTfJRUC66gnx6v89IAlYln53Ie1l3qcXCE8VnQ9qbU+EZUTqk1VyQn7gsPhZE"
            + "2UF8PtzQDr4b39B+fkv7MCnLdlu03ZdVvSdLcFYrmde6F/RqsvvtKCbDQ9l2lbVfvZKJsugo6/t7srzTem9KNuy6OHqExFpWLkqGMuKBZV1/V5Izi7XsFHVnQE0c4QxKHiJy1IrFJ/J+"
            + "/eKZs4eXwqtayRnx6Tnt5Kz26zz27WeyHQvyOU/pkx/q+YqkdV9U9wZbhxVZzmu5XUzUdYftYwrtPSbFq3797ZD2FYnfT4uqUUnop/GsPrsqiWhKPqxnp0VdkG7VdN13RWUzmkcvaqcc"
            + "61gmCqLxUFK0iOZ/fS48LH6flO6dEGWXleVe0D0u6HEQ5+KYpOuWopgr4tL3JI3dsnhrksb7+ruou9kz3tIO2GJE8XtU8he1K7YlTcnVpGSiS1eynS6B8xyJ78uiakfX9hqnJKVrkpFd"
            + "6cIJfaIZrWG74vFtXW9A/C5JujZlVcZ0JXvVNenFsvbvtuz3k8SfVXLbGdF4TlJ6Sb72siTxvO61rPsOi7635SsexJe0xrHwqfb8pii37q9Ifm7IvtZkSauSng1J2x3x8ZJ83Qfag140"
            + "e4SdD8jdiOThQO8M699u0b0ii2q9jNqPcdExpPXbSm9JXsxHx0+ZrNi2VnICS7WilXQF68eG5PbJUL5e6dFFceySJPMZSeEFyeeM9GNHV+mWBr4v27gRnxH9pTAL72a1e7Naw7yodM56"
            + "Vtd4IDpHwlXd9ZQ+9YGksE/UTWnNVaxCQf+2tPc70h1nQbZA8+Ki46NMOzIQxqCgrOtZuzr07p4oPYyvaCc2RF+HdmhOe7soqmvapyw8CT5RRjdOiqoXpH+XdJfLimOe1t5XtG8lecCr"
            + "so61eFmfsi1wLLMElXeIohwpnpK+3iUCmdPuVhR/fCL66rEf6Z/Qo0+r6yQmPpBcb0f78SO4ti8a6uzTiGxMIG8uBHsGR+C3dIdzwbGhpbEoz7ga7bNWnzCzHhQ940SQPXmGewHantPz"
            + "CUl8TfLwAdp+NjiSuSX5nNfVV7SH97T+VaKWS1r/XLTP9n1344do5R35qwnxb1Art4XJyAH2iFmb0smaqDLK09K1NmMR21jCQjkTcUQwLukp4N0dmXboCjd011Vp7P4TYoPT0qrTonBA"
            + "tqCkn78hHp4WNyf0muleFafWoyXpjGL8W1DWkIRcF08t2dvROZ9j3floRHJTMr2p/X0gOXo7DmnPBvTemKhrxnaum3xkASylQE5uW18jXy3ye5PspKZvrEdHpLabTUl+1N03pPPzks6D"
            + "J8AOekWJuXYJL++8a1AUntV+D+jnSa1sX6t1DLGq/d5Csm6Iyo8lf2VJv7Wpghb1yK7NiWeNaK+8qVV4N7olDT3ap37J4r52wWusEHknJCyEdow2ER7gz6YlB2fCbVFX1ze6dP2D2APy"
            + "UiEf2dBu39BrW9rHRWzQ4zPbMa3gVUXkT8k7TIiafV3NVuFC+DVR168r2hqs6Io72t+qaHwn/gEWIeXyR1rxTVnKuu66ILl5IOu/qX83yAWX43Ogqo7OOrRnzrk7Q0eOQLdxshTR+fmk"
            + "9mpSryzolbru2wmSUWQV3eSBe6JvC/nck4af+lpcd1R8uiz/+ar8wqT4tqTYYlp7XiGuOS1aOyWjc5LSJWKK+9o1I2A9+PE6UrSv+y2Jujn9XRRla3p1TzplL/JSjjmYgpOirAsLWcoR"
            + "nETbw/XE+Cg+WEdG6rEIFpkyi01dd18251B3qX2thHbrnifxDi+H74bv6PmO8rxpyW1DdO7zvE827L74sq7rbovGLbAD87oTXXmge17XT0dqC3B6T/uwLenslR09g06ljGJIu2kspCNH"
            + "9rLQjq6/7E8ER0p/mmSUltglvEKyuPu63+NsS0G7OUXmcE7y+bR83wuK0c7qlUEsnaV+htrZu7KF/dqNDdFxX7tnfdmRxypIY5flP5xPLOlhDlp+9qLrbAfS04s5aulIqR+9rsK9dr3x"
            + "YY5UDQ+RusTBRizkn2qIqk3kx5Z2V9d3VL8b64+hb4B7jYAsGZ14LnxbkYJ9+7kc8epEo09IGz7SVc3JhmR+Ues3BuOoy9GE/YCpuqbnd9lXoywbemwTiSX6UrY0RTbRXnUblwpfwKuz"
            + "XHKTZppSS/w6WGUdubSleHz0MqiVn9CeTmFDp2Q/vxl+SRy8JGvTLVoc2x1Iu0uyHyu64oxonQo/j85TusSDXXJcy+N1RWz34gJx8rroXZasbpNHbSqSLoY2gtgvTS+Sy4djC5MdY2df"
            + "JqFt/ayLyn1wNyOzptCx417ciY+LO88Qd15A/06Kj5eQ018RF09KA7vJM32VJV1vR5yoah/eEtc2onGvZUmjbfUVaVqmXO0B+reAbdsQZVv4sCloS/hXv+5Qzr1CIcfd2rQnDk4gx4F4"
            + "dZFXfjP8LzAdVyWNOO1rP1d1l1nt3uNrNRPkRefEt4u679Mgu8/LyjwvSp9TvNELZrklDs3p6pvxKXCG+7Jcjqo/FteWiLGviY+WFaP6a2Tn1hA/nCMNQVkTG1jVtduWpZDzrvCIn/gy"
            + "GTWtDazLDrQ1sd7XoG3rC/zLHsFKu2XNTouDU+LKGXHxoqTnWXmKF6SH30UrO3T9fa34quizLe0K++zaJ4q43xOF18BUHK0tiprF6Nx+A+vpKpFxZuODGf0Kxk2ruuZYHr8Ucv/e9vJt"
            + "Gn89/Gl8NbxJpbVtRY+wM0Yfvdtrur5r6Ubxl+JnqevGanZI8gp6PkBGMgnuYil9WZJ5UTr4ff12SmuZ1NV3JH9L4lnSgEJwbntX1Dn6+iQaZ3K07Wh0VbTu5JbtECw04M9LkgTvu+96"
            + "Lq89JapibHuJwrE9NZWOYfqpFEZQ3inFNq51OJ9pkeu3dBfn83tfqAY4ujcS0ROMc/RJKp3XjqOHl8S339K/U1rHKPGM860N4hcj5nOSE0dRS6L5TdF4E6RiQRSvkA9uYXt29TNRZ79X"
            + "0S72Bctqh/4dwpoWcuoSPlxEosIjvAzhh+Gnse35RkRtBbylJsnfk9dt5DFjU2v6sjqTMddJPMOgnl/kcUqyOUMk81L4lqg2etpNv8iKrrMobt0RHTVZzitg94uS0evkSMZInC0sEps5"
            + "7j2MyTe7hlEUTY6NnfUMa39DHnumKLoJfcVjXSw8Yk+TvDbynocIB+va57v4wRaW7yB+uWfvEY+sC2cklafEsWclmZfAJp7FBzqTnyLOqLHyFbRsLr4Bxn6EPPr1O6LMlnMR67mJbKbs"
            + "xralDBrsrL0L/NkdNk3irSSJTaStmPuKQh4FlPDnjmxNrRGu9bzStExussajxp2+ulbsevTzouS8OOX8yFHaGeK0l2VhXiS7dax4GG3Rb8rGzGnnZpXZfaxnlld78C29siYa59B6Vx8O"
            + "8xqL5cfdCo4SIjFzEbu2SsU7xg7oaeUcDKF07C1KVG9aufQmH3/EcyPati/e19WviD1TzapPWjcjGZ2m1vCU/MHL8uqX9fqwNG9Kz/1zEly2V9qzqQjmQzzCbfHrljTPcmlP7lxzHc45"
            + "6urS/XepqBn58u549Y3YF5xf9el358NlVlEOhbzOVjiueQe4XMx7W1L1yJmlI+09/VylUrdDlOTHF+XTddkO6cRJSePTktGnRN+06HtFdvMVyeUI3T4j4u+L4qfxcu/cNfyd+2Juy2q+"
            + "I/93B09uLu6Qr2yImqok4ZZet7YY4TJ91sNdyeAK9LbATRKXKjmFj/rBDM51htZxbTfT6q7nkrgjHXBc4VpkjSziq6RzSNpmlOW8VjSDTTmNVH4LdP6EqB7U1V7VT+dr90TRW9qtd8TD"
            + "G6LQ0mhsr45vWOb3muyAI77bROJGB1fAkJq5Vt6jupkd5wXGOlNFPTxiW5JVKeZ+wvSdlPXcixm9LubgfWnK4mO7x0ogPbYtjlzOiLZvy6pcFG0vyKpMijZ7fFci6or+jaVelTxWgr3B"
            + "p/IM75JZz4mPRtCM3u9iKSrkHQ/iDjq4AY5Rx6+sS672cova9uNl0KZ2L0sGmpY94iUe8i8EW5JDcjNjBJvRccYB+e8XLUwZWzZJnWga3HpGcvqSePdt6eDTouppUEvXyMb12SFFQdfw"
            + "2vPi3Mfioa3KVWpKtpwH7Os61dQx7dw66OWyXlnEJ1pHIlqa/H3bUpbyLLBw3I9UPI7VkuXJiMg3QHV2yOd30PRDRcJzxBBGKT6fr3ez6n5Zzj6oMK/GwXafEkWO0s7pcUGvmPJR7r4j"
            + "qQzBXsAR9T1x7ook9R65Q0WasKHnHTn2sIU+ruBNXCWsgVXu5Tle4djHVbCnid4O6iWP5hKHos618nXFaStktDU6VQ511VZ8OqzppyPBjS/wb5jVGwuxT7+IhZkUH43Dvig5PRmMmMyA"
            + "ezkj6dE9jQVMhTu69j0qLVfkKW6L2n2qc0fgPBFOOs/eEv0pkz9CS5uiuBYf9sIUqOGXQiH37GWQ7eyRbPcIf1fGW9rS1Iis94kdCuLNmF53tORa2xfpu6DVj2D7L4qeZ9G4i8SiPeLg"
            + "U+BmY6Ci6/EB6I6znFOSidvi2hXZ0buS2Bv0Nu3r3f3Yi8w51y2G1JV3S+9fxQLtUmmuU59IaGAptyuFvAupAk7VcZzpxljM300RjuXD3vIQKTXdA+EAOVr+EpS3CucukRf5cVYUvSSd"
            + "m6H+16mfJ6kFjupzRviWydVP6/N3tV+OHt6Lr8cPxKM7omGNWOUkkukM3ri7ayS3Rd01sviUScQYji1lGc+Q5RrnGr1p6zqWzaMc9TvKsVF3aqznlakG1eM+uozdj3E/fhERHMR2movm"
            + "2yhY/ChaNwA6cVnPHAt3Sbffkv0/JemdDK4HL4iyXe3bXT1saT4Vla7FntG7vfIiN8QxY2RN5PcBdaUdUIVmfBhBV/AMBWLv1GVVpOZVyHtoimDx1kHLZjkYczkEK6zjO6pYyJp0YP5L"
            + "9C9hZqka7QzoJbKFIXLBZ8KronZSv88on7XtuqorfI8aVwOsylHM67qfK0izovG2aHRXiiPxBZDuCZD+e+AV9uSO29xtUTuuWZeRyNQNkihs+4cSNYl6zqsK8UtLV92nRt1FtahMh8eB"
            + "ZGNeu7gYv6ribmxiUvJ5EhszTDTqCufz4ZvUEtfpYNkRDy7qNWODW+jRu6LqI2UT14lgnLMbl+7W6m6QH00Hd1XM4am2csRrFwlN1qQEAlNGBzugqXzsBQv0TyYs0f3u/rNHb1GR+lsJ"
            + "OfYOGh2fja4c9oetz+W4PVTw+7EgKXs/Te73PPjZtGgNVOEqIHkL8bLedVeoazdVccYR6KxodH50Vbu7pujS0f4ScdNp8Op1amfrVOkOyY5TraEQ2rGnK82lvCuwmGuj+bZN/prl/blF"
            + "vFKMqT/Ksj2ox3hYBuMybvAUUdtD+vroHqiKjhLdG441jWBfhn/+rRP6u6n8NCQDM6LYucKkIhjXPO8hm7uyHz+RfjpfqkfLr3O/PrDG/mCqV2Kq9BXCKrGidamFJSyRm3Tl9iZ1OrXt"
            + "6XYs5GiNKTrQbrb1sAT64Fg97WdFtN+K39SzG3ke78y2zAqGqav283cMrGxGcmlM0Hi89+C8OOtM+aZWNB6MWb2gVV8RXcaa3tHr9/XzGjntHhHxsqzbEB0TU9KUhdgAozQHl6Ev4WJd"
            + "uUz25JUwc6XzuLOtRD+GpbMLa2nszlqRahA9rP8o9mAlM9G3EP+e1nZXu2yvNKSV9ul79uEjcO80/54nwqtSi3RPzhn6HgaCMZ5t0WAkaiVeEg23pX+7cUy+/jXwiVny3k1WvwVyYvk+"
            + "ofXNxtQNtKn3N4iMLaFFqhaFvOct0JPXjswq8NHRTjnvh6zpW47uUp7eTR24H0tU1b/99Jr8tu51FfxuLY7QQzOoq56n13NMe31RVHwjFOkG6g0DePYzWmGVOxjpeDu+Gc+JUnu57fgL"
            + "3e2k6LsWbSPfIw9cyaPdcjgJ4n9We3ydngjj/OsgoTviQUU71AXeX4FXKc8v0hvag2XfRYePYtqBfq3C+aIRVXPeSEc/3x/Us1HZ5uvxd0Xvu/iO65KeEeJKW66nwZFOSevOippReRtX"
            + "E07h44v63RWbjuA+5U/jj6Txm+KaY9xrWtFQMKb0ARbaGOEqubu7C4fpVbig7zrayXQ1dxEswgFb+66Qpn+KWM1IlbYiGlLv6iFItXfF3TCt2I3kuqLoCLuoa6cKRgZCNhKcd/5rfeZ9"
            + "3XdXvrgibk3qHr7/kDj4imgzNjgOVdUcPayAIzZY0TI68Jq+W5f8NrXLN/XKBe33p6LvSo4OrhODdeh+tsvTunIN3+R+Rl9xl3rWCvQ5P9hERstEtqnDtUo9twE3T9IBuhf7ud+QdtbR"
            + "+4HkYYjK1iDIs+9T053/jbTsQRzVPa7oKj2Kocf17TGiuAv0tA4QzRgx7AIvKYRh+sAtX87OHUH8TNQYMeqg83U6GG/6SCu+Kz7NaxcdQfs9oxnjkokdqhGdxEGdsr4tKOykM84V4Q78"
            + "m/euQeesvcUBOlqlU9p8L5BXjKJfQ9qJB/RHjhI5u7NoMrjT5N9R9ekTjTfFd+dOz4V+4qky/s9R5znQas8IONvqk5S6yjYrrpsOx0NvyRPcwkYZezgjTt2SvC/iCa1f+6AuRhPdH2sU"
            + "3ll9hlykHus61XVnNBFtKuV5kCW0QWV4R3vQxcqGsOtGoLvyaG8i1LCRVbzfCDbsdDAu+R/0zJbXveLjutt2NN4yzlV6qf07xu5jYmwM/N1or3fyff2e6ae7yFZ09Z9pH2N0dfKi6Jgl"
            + "NrtDDL0D/1LnrqPfC2BSd2MhpPVWkEpHK3V9r+3rA5Tbhxg9ctVmgPpul1bvfodeOrVKaGSLLtQu7JA7ck3BGfo5/is9BFHrvip+nJUP6ydePsF1BuC0Pd4yUV+fODMCzVuymt3a/w90"
            + "987gGu270kLH7caGmzn26Rh6FepqVOXsiQd0d3vqWe32OBxogYWVqC8bH8zyWDr5v00iTkt/L95+gMrBGJ7MlFsbHSUYl3CUMUBHm6Nn8+w1auyOmD6UFl4UHZ4TO8kOGK13zamPvpVR"
            + "0XQk6mcUZxvHew9e3aNLYImOngd0nZzT1dxLcaDfr0kHEw7hLKiBregkwncPYI/uYp3bB+8aJIOr5X2G7Y7dFvV01ysHyfequmc/0xgtMEH35lkuO6nmeq8vgoRYTt2lModVdPfGJ9GS"
            + "VcSzDtMl75jDHRcjYMMzePNp8nrHdHe0PtvL2bx2kvoWnOt2wIltuLeeV8MOiDMSblLBGi9r38aOO0EO4ygRpW3pAWh0hvTtkZknfCr1xHTkFKbY1H1Pw1SaB8j0N6L7xwK+0Ds7q3cq"
            + "cP6aeOMIxvMn9p0DwTjRke5o27Isn18TBUZdeujHXYpV/MSaaPfDyKb7Hm2h7cu7g/GYHbCkbTq12h2gBdCVPbruQp4Bub/D3sN7UQT5aObzHg34Z9T36LjzPuVQXudQbjN7icmKyNsz"
            + "xFeWi1vxR9rDU9RK7usdI/E9eV5S0SsfkoHPULt/ObjPdILY1FnPIvHwKV3ffajvKYpdIoYuBPfETTAlsaB3VuhkqFGny/KIskFXfwe16A4qRa4iVfJKkntA3cmS5fMah9gYRy9d4TDv"
            + "TXdHnqnrpGqYshL3Tmd0z07h16xP75ERus4e6HgwPr0SvY8j9A04Trwc3HcxLR4OS2Ms27fFkTU6v57CwxpvuAVitoUVr6K/Le3BPMjhClWjZl6xSx3KFbCUbnLWKnbRlqFFd/0e3dX2"
            + "Z/vgD8aAq9BmD1mmBtRJdjNGz2QXecBpRVxdYJCOIb2/O3FdmjIFntuF/x2lq9I43liw/lyXZDwdjMAOai9PS/tcxboJJn2ge76sK++Lb0bo74medSong/jMTDuySI16gwis3T3fBAm0"
            + "DTEHbSeKIDSWMGc65sEW/WPD4CxLUOis1/a/FdsxeIf2cYyu7B68WSXPAPb0KXf4N2QjhrJdekOtjV2gKnVFMj3B2uWs57boM17q7rZzitUG8Vir4sk9cD/jTfZRxgRdcdjEUlZAZDrD"
            + "Eti7e1M2kM7WcU9HiXy0RJ9JGbShB8vWog8p5W9HoJyOkhzPOvM+JAoo5XXRKpo4kOOY7ma09xkiMy7TXRnCZGZpGAsJpfQerskv2w5l6PbdaGtqrHKQSmBA6hviyrIinjV9050Gt7Cd"
            + "95HPNTStmzh8n74/W//25MoR1XJrX1de96rg/1I9xd1qXXkdrCvvqN6nWrqLvjaZZXFFrcrckve6xByVJxbOwf9eNMw1gSU9n8p68BrrdGsO4s+uoSHWGGef7qldoztsnH74c+xipK63"
            + "EEeJCLfBqHfF1W0mpBpYkXaXUYbUVahdbmFZt9HRUo6HhbyWWZGsd+Hbj9hr57QH4E972KMKva1d4FlV7O44faNb8QxTUadlDcqgv/uSuw2woTPZUNgn2l3Dsr9LZ9oB8W4EfS2ynipx"
            + "67Qk7kRwfO/+k019b4jZonv07BhB3kYD06xYmkMJcKsIxt4AAXWe6Dik3X2U6nlFcrqU8STEoZFjETtwo0rfg6Ny25IBMLtu8WxYKzlFZj5Eh94ikbvjD8dal7JqMC67Ah5SJxbeI6o9"
            + "ApvdpXfGEbi7p8b07WHxuopMuvtlgp7hJV3hAX3Ph1QTWnltuYWOZXlXS+pN7SAPKYbK8VRker+OtnXxySb5VA3qO4gezbcxOtwcB/fTv7Ed3Zs+hbccw9JMyqLN5vPdRggL4ZezBujv"
            + "Aj3wzmQOyEpS5aDBfIhX6crtJB3Xxj2dJd+jJ/qkfEuTqs09qiu7ZIQHsV1BLoaH9fOEgFWw+mUqEoXQPK6qpOpVpBLTIMpOHCyQt9vWuIt7V9xx/OzszbLt6LiJpzoNcmVM9xY94GtU"
            + "yH+QuQO9qNUasVzDrx4Sc6TZ4P0cOx8AO3M006vXxslK9rSn02AERrUWqPulTHyXmCPGQo7upb4A53BVrHqL6lVCMmNM/X+dWIrExTq2qBLSnHARrGKfeHxAtmMQSzLA1GCRq23FCvW8"
            + "Csjqilbh2Nq0fD9biUtgNK67WnbWwNiX8amN4/lg50rO8pv0zLoq/YD+YONpjstcsXRfy148+oyXa/dQdxItOm7r1Yp2mVRNc3LtqeIKkWXEh++TSabZ3S7wu3LwdFIXFDUkodN0eIyD"
            + "BTqOqDLx0k2H6zL10pvR0dB3M+Mjq1ThepkfWQX5XdD6V3IrkVDfEWLGhCyPcE5DI7re0tDn7AEL4SCvmDqOPgAH6mCSs5NIsZRXiLqIN2v4xX2sfqoldOeIbos8oEEslqaxB+h7dWV0"
            + "gu6jAl2U48zTOF5eo4LRAsX2fefAjht4uBeyeWL2Glcclq2dp+54E2uxj6VIcZQnew7owe8kP10Hj5gMjhb3iUWWYppfrmFBHW2U4Hiasq1Q9SiDoUcQE6PrHaGYn3RQoLunxSutmHqP"
            + "bWX6QfsGQV86wwlm5NLcqecSB+l5MhJuWViTPT+ge93y79MevpXtYzXdvzFKTehuvEMlfQn6yvnEdgUcI3XY9ILYHYDcjTDDu0rctMPnNqmVeBrB3qURU2ZmdKIQ0rRsEazSuXmDKkk7"
            + "R0oTDBmRQQhp6vwIbGIA7SiD/04zndeFLe4Fi66EuyAgRlk8T2dvVyFLm4//JFsQdZEpAkdwjpRdp7yNv6iBnx/kkWKquPUjaa7G2tK4F2GYdxpYiyY5kunZJOsrwbXUz5HwhALYSeqS"
            + "cAbUpD4SsJmV3A4lzetGH72fI+BQg3QHxDiNtRvTdd1dORacIbqXoRB28r4YR6u9dIT+amZ9LDIVWGIi7eO4Ai60TEdCmudOM7wNPlcNMe8M68pzGEfvLfpmK6BcEbubJoC9/1v5mQIZ"
            + "UbRRjgzdyqiBHdEnXUQam8y02dr05V2aRtXSDOIJTtkpkQmPhSlm2+2vpqg8rmJXNmLSe0dk01z7QrbLTnfqG450nY/foirirPQgJoS8HlPF0RMbGZYtovtpejnd1br9sMPDHUpGVjai"
            + "tWOPec0mGjsMltDIsyTzax85OcytaC8z0oHXi+xbFV9gXHiM3R2gH2CaKp110hM5W1hIa94+8uNe4oIoP5/Nk7/Uqcw76lwEk10lkjnKLWiKElNPRrKAEdSuPWnaSVZWeKRXOvWENYhF"
            + "PSvbTbUwzc8248Pe6TK9mrvUYA7I2CvkcJFeY1vLDvCTUeKnCWKUQSqwvfTTH2A7d5lA2M2jgTlJ4UFM/v+5bIfpi7txhTi4EraYLt1EahqxfY5EjMVjTKTn+OyY1HmbhYQbBSTDdPfl"
            + "MwmR7oYFYpKM/NRaW8CDZPmJJvtEXwldc96RLEMLPDp1g3aGhPpN8XB/xyh+yZJ/l5NM1ujtc6biHGqBvG4hGr39YfaA7vYVJLiJTV0i/qgfTzuXOJmgRNybenszYmbT5EztKJ9i7hSH"
            + "VvA2k3l9uUw+Xoup16GQn/6REeMX6LG3b9iOSWtTR2hEgzKkokx20kdloRurMi2vd4ruItsu59Sevt0lY9hFZwI40Up8XVe9KP6tUGWaoy8gzXht0Ud8GMvH0f8hklTHNrWxnTK4VAEJ"
            + "2cu7Njz7tqFrTYCYGuseIopsd4K3iL5a9H2nuQX3d23Tm9qA17Xc1xapPZdAWbrwgAPy5ZdEi7tsh9FO5yE/E1cuBWPIrhE5r1qOn7D3s/Gn8fnw3eyI2Shz9ErelZPs4z6xZgGr2sqj"
            + "tEjE1g1q2YM1NK71gG7HSI3hELTFuPuiPneC/dyOaea3RlaXanf1PL4sESnEmM7CsT02v3rh8i6etBPkqI9646Toezp8i3pWQ3caCv9N33laV/skzugzLaaAXs97lN0r9lQ2R+eWu+SW"
            + "sLCLTEcdUVstYKU7sN2H+LqUfSZ8x3HMMDJ5yHTVARpka1HJe3N7sBMH+SknJWozZSqnDfQ05jlmPT9bxJ/rIksaoe+rCZrWiYSO8pggY5kGWftU7/t8nQlqbD4JwSj2mjxclWraNdFU"
            + "D6t5D8M2fXxbPHO1yz58LaZo0ciAEawG2WXbT5eoxPtzzv726As2H3eg/5AzcFK22sz9SUZv6SjzLwGLWicrPspPskk9Wmk6Jp0okapKKYqwBXWF8jwdIAugWR8j0baK7svYjUbW72vn"
            + "zlIX+zB+DEK8BYXGYPepfC3gGZrg/iW6O4xjV5lYHKA+2q2dGs87sLfB363ha/ScJa+Y/EcW2nhg6lrN0Kah0I8MOuJaz3vOj8gJvdZhspVu4tcDIrgp+pgGqJy4c2WP3M79QyvMilXZ"
            + "zX55hl4muvplZS/ralfjG2EFb7xNH9Ee9zogyznKs/As71lOyFY5pEp+gdqd50+cma3QUZ7i8RoZfC3vmy7k+V3A5mdEXxXshSWhj9x1lb1t4StTpDvMWRDOFvdiukIfKGAHZ62MKcL0"
            + "CSFvxNdkRbbQnA7Q+bk4SDThrtXntD834h+Hbbps2rQdspNHsZDj+7a1Dbx79biHvcIKB8Hu0qk2K2jeJrn7Fpp4EFM8Wjzuikv/FtHcLibTepFW98etgve0s1ojDYNg0cW8f7wAQjuc"
            + "n1QxxBRJb3g3/qXkcwMd7SbTvSP6tnTfy+GbzDLNxQ+D+zN2QS4P2Pk6cW4XeXY1rDDptZ9nYqlOVYGHHdiXcl4hcBzorHydaOgAm3IUs+Ou9xhTL1wHZ9oMcc5HF1wpcgbJHvFZHSzE"
            + "84YX81n+cv63Fs+DeEY6IdyLeCpcj38e3yYXCrxjS1AGwXQ30kXd404sZDVJ6SYd/UYBk3Q90E6OQsVerk+7uYdrgh1XOdOlhP4s5H063cylpc7gg9ievjiiEtvuZmyR3w4g4e7m9WRx"
            + "nR6nFjWKFNekM56midSK2BrbqFHQsyOijQ/lBXqV/bwTP/rClFgHPcbuCmyIjl/PtvSZW/EDuJiqpTt0HNax1DXijphnue3O03TGWRdx2iL5ex2vWcfKN/JsqR5TdbWSz0s1WX2JbH4c"
            + "eTNW7J7bQ6Z6ajFlFVUmg4ap3A3n8/H9ut8GqILt3Sz97Ita6e0vmQAYFv9elIyu6lP/MnNf30/E5wf0E25gAQN53D4YVkK12ufelfgtVaiaIAL2DdvktqmGmZDdRj59kWgq5AhTmoFI"
            + "3YGpj8Yx3Rq9B/ag+9izYu7T03lko3j3kVCnI/cdzqRYkuX8CLvx5Se6zOjxgvj7Rvy32V78hR6uFC0yr7BL5LKPLTuK7c7EkCNdlZBiNMdeNaK2dTTAyGcJRL6Zn4xUj2leoX1uWOr3"
            + "d5Wvmsd8qX8vC7ZO9mdboCQxn9nppN51nrzPGe0aJ0u8JkkzonGVuupXnTh0Qhw8K37/Iv6LrKnvfEy3wxY54hb2/jA/nypVGrO8O7oS2r66iM/fBiPaorPb2XORicAUx7Vi6kcthZRD"
            + "pY6jDiz/urTH0UnqmDqkJ2QFy9s+XasKtnIaTznIXMksPb+fUtWvkd981ekZnfR8dAd75N/OXEW6SUfqat617J7m3ZhQrfZJeQGPZ+S5cZy57dOdm3xXmkffB5V56NFTN3/ym4Es1XlA"
            + "OuVqA+0cVEzpUwEcO/mUh0Zsn880ymmAU1RRCtSMb+lxlam7xa+YDGtPAVSRE58q8jvZPeneXaa9FjiJLvVMH+b50dFx3F/BX6TJs5Qp7XMKwVHeP33A2urHp2S1O/5Tz3cv0ZknWHwO"
            + "Vwv5bIIJjdHLNo/dnQVZOMSj+aSgS7LyjgfTGWF3JGX3QBfmvjDZ8Hkbms58a8Z/rvzvhuztB8wPbVJXPMBSPMxcm/SDdVI/ruFD9jj5xdHjGlpaIZNr5mfKPaQvy3s3I7huH9jSRHiW"
            + "Om2JE6Fc9TsDghKYnm+i185h7D0829XLqQs19GZOq7xOdrf5tWdnlNjfzqzAmRi3tS+H+PL25ONe7o0SytpL10cnPvqQapPvukdsbH9gVGg3l8sYHz23rISnbFHxS71VJ9A678+ybEwt"
            + "DnOlLfHFkj4UUreFax5TYIGp99M9wWucO/Kkp5/4z3voTUJdNvNZujS/nU5q28+rK0Ngxj1YkxqeZz3H2I3wVYgLCseZ7EMKU92ym7pQL36zXzbxFJroHoWz4p3zdU9hN8n/xsMGMWGB"
            + "7o8hMtwBrXKWM3FWsIDNJ6bvD/JTSHfJbPeI2LfpFmthDWtYsz66tt0RMAeWv8onmsS9R/Q3tOKjUebDvyXiiQq9pz2gmM6qjH6dZf73NNxaZtajwXk23WEppt2qUmkogE64S+FmtF9Y"
            + "o871pCfr/kfyo1reQ5UmKxt59a55POE7RReUcdNF6KtDm+PkVHuMMc0lhPBZCjN6G4awvL34pdRh2Qd+OZGjm3fBkjuCpxPdRToveXB//ojsSh9no/WJ83fAoT3J+wkTWU920vJbwdhZ"
            + "QiN2mWrdyZHZFrXlRJ9PaNhj8jNV+MohSY+nKI6OK5kPT7OI8eFZvL3kCc4b+znzp8ROjcsvXKYS1pLUrXG+ps9UmKTWXcBOD1M37ge59klAvvensi/2Lut0Qn89fT8O23luux138hml"
            + "GOt55neU1+jOceLnEuhYjP1gKsOcBrSeU9eF9/vs6RBZPsnrfLabjsxh8a2PXroy0z/uAbNNdJTeRfQ8Lk9RBEdxTmDU2DmiO6U3mMP+VLsxIV30OWRPQt/V4L2bIwbxvOU+lZJlZK7K"
            + "tIHpOxHsj+dBunyuXI2Maw8/28oj6Bpo0KPT26nLqI/zUFPP6VmmY5rR3DhBL22LzqAAVUbuBhWtlTkLMtWzu8nmPa3tjqIPZUPvx3PhCnnf1ceen5H+3A+eFP2ECrOr0wN0lG2D7WV0"
            + "OKWTZ4YkPQt0cQ9Sf0/VqIUcxUiVrfX46DkPKQ/upmN9DEzIecMF4q3esEk332lQogXOBUjV8Co4yDZ9G1l+ep8z9hfpDX1d9B3Q0eTelDfp6aw/VhM/Cs6H0olegdmBI6YOy1rRLjlv"
            + "ylhGwi2kdowpn24y63mmD0xzL7Fn+39NyPJovBOE1H0B7lqf5DyHaSYOuvCrU+LLLmjzIhl8nSrBgbi7xfl9ju2MCT5DF5FP+/vfygga9Hneiu/rcT/6ZNf5+Dj7kqKWXeJ8U7PJ7Pgg"
            + "GOMCkx8ZHmyFO07SxdJFpvBAu2w/PKJ99qTWw5n6RGE67WEcdG+M2QfbYSNEfcwujCqLMdbrk6c26FBO0ZCndA+J7d3D84wk1GfqrIh374omV2FX45/p+X3mXmeR76+mb5UTSyL4b43p"
            + "2X06+X3G4eyxDg9AXxWMp05c6dPZHUM6E3e8dsS0WzPXwVSH6cb7TYEKpc5vnxPwEj58O56jz31FsdMWsa+x5wb9hytgvmv0w51QPPd93X8u/jnnADpiMPJ3ldNJ6vRRtbPc7vD5yObt"
            + "sE41sEUOthk3saFlOrQ9tb2Vc8S4my12R376+xHcszy5u3SZk9baEtae6O7MMyJHIa7YnaFifin8kmg0ynWKLr557cqdOA8etRjdaXM+XKfHyKeMuZfnG8Fnw3o2291fs5yG63juFnGl"
            + "p0M+iinvGwufz+dvkJ+Oar0bnOrjbr0jJm58QtQDbEYLW21bOk43RjoHIZ1E0Ek9z9NjSzEh6g/P3eki47B/SL1PxmZfCK8wZbfNGVvr0kf3+TonyNC6GH2S3IecDeDTW/roBX9Bdumm"
            + "VniHiSYj1O8TQ92mNjSX52dndKeP4+ftp0/f8Tmc17WPd5kGrmtXrTdG+JfzbKBEz7yt/BbdQLtEUzEOgTQ7irufn9kRY7sOWM0rB2k60vO8nsB+JfxAtJaDe52XFH9mwedy3JVVmUWf"
            + "TusTHxLvL2OZTzC5/WKY59zE69K7Dzk7Z54a+h5Zj7sAT9GJfPtzPuNucFXEKMd1otf11FVIpOjIae34JAtz5GTwdNgWHajLSNQIUbMpu0ce2O47SFY3SecAeK0nJV/UnZ4TNy6D0Y8F"
            + "nwhqO/Kn2p1quME8oico39Ba3osrMZ2lcC58J7yqPf25dO49/XyLc3Pm4MdmPl/h888tKbcf8VLk3MFVlJNaxX3x+gG9iO76OMX/pXETP9TKMbTOcBJL0mIyOiFrw5waXSenKBAx7x+f"
            + "61vFIzzskT7BObAzouA7ovJ55jm8F0ui5qbou641n9Dr3ws/ib/QKwsxzQRdDt8Vzc7c/zK+JivzcyZfjcassb4dfa5Gn6O167MztxeyRSacByXf18H6fOr6KSa9nCtvxWZOXyB3W2Ie"
            + "8fC4IjlC33oNWYpkhge5hGZE1sOhkFd/znDq5Dn44/MMv69XnI/0yw+9Lss4qKjEZyd+I/xW+MP4Y3Fqnmld29Nf1aevxT+JP5V0vikK/4IOs1XO5ZzTHUeofY9RbXNVff34BIp/kN3U"
            + "c88lXVMO786eDd3pAjN6PrN6h5ruHiseBg3cBEu3/+oAP7FNdbdegVrLOj0X6QSMKvNTk8jocJ7XGnN4SjR8W1z6Zb3/MTWGH1E790lbF8OvhH8cfi/+d0nhcpxmVr8n/EPtzQfxJ/GP"
            + "Rdk7+vsmk6Fz2Psd4kJbgl6qQKX8FJJE4e9k7kseoDPkJlN723GU2T/3I12N22Q+6cySQSK2jHzYiK4r/D7HvpczEg7h8TwnB6SJ2UEqXZ1YrzF46cryc+HXZUEHxRGfJOrdvC6Jc1fi"
            + "69rfV/Xu98Lvx/8i/u3Fy9T6t+I3JCM/kxX6o/g/RN91zpqZpa9s/WuQin+aBbqujzi187p28IjTcoeIUN6LqTenid/tJZ/wzMM252G4y95ViilZwCF0qagszd2y6WQMxzoT+AcjmBMg"
            + "mT7v4Vt6+DzKc5yF0BPeF0fOhp+Diz0dfA7zH0VT06XYxRbGu3c7vh3/QFzzXL21z1HJPHj20mOz+V/LJph63BWvEsabMX9kBGhF9B7m/8/RXkzz54P0ty2Q9yWEt5uuUnf1utbp83Dv"
            + "4QV9BnnAtqRuoxnOUetARp8T9/6+pNQdz1VZyxuSg3d1zU/jJdme8fC27Mv/0fV+GAroyU3J5h+Jsita43XOO1pE/xbg4OPypOey0yFVLnxmrPt6OumTHQ0trtvuj97NO8emeMcnC7o7"
            + "OPHTSOMJsJcO8a+m95ahb4jIdDI/L+AEJ1n4/8F6lrnCX5Wfe4ZY9DVqeEZXZsW/F/WJT9CxbmnpScntFcnRjij8n/r7Y2RsjlPR5/B/C4+Vz9/IduOMKDqUdblHltJFJ2uZ6tm9WEK/"
            + "j/L4t5tJx075xSt5X2+BOe5ABcTI6lVOZr9Pxa6M1rl//2V9z57kKc7MmZK9t432yTkv6ntXQaPfFce2o/1GX3hLFP1YMv+P9LlNyeo96eYb8Q/j70tTb3Lq2CJdZHe+RjpD+GeZM7Hz"
            + "8nV3meUuUduwdzhkei/La4qpQ7+bE/tOBZ9Q0KTuWcC7l5hqca53hfOLb3G2uLvI7Fk9n/AcMeQQZ+X8EjOqZ0B7f5lq5Z604xfMmQ7qE01FXz+SJD0r+RzWXr4e/3P8PdH7c2IX8+8O"
            + "vSyLnLb0+P/p7XezNHNX5LTuffqHO+HGMuchuu+0g8qlY+gOpnFPa8c/oY7SztJr0b7bNfX3OZfItY9+Zrp9hm2PJPIb5ICuelzQ81eRzBlRY5zQedgn4liR88YGwsdMV1tPvu0IWbL6"
            + "nyRdfybv/lNOsPLs2rvaw1lOuK09Fg39V1mBs959htCdaDyuFXs4dd6TEIucVFgN6Sxgd/z4HJHp4HuUmZqLVGS34jQnjpSCPfBdeht6qKCPcF69TxXz+a/PiJM+BfabnHh0kf9xwNGP"
            + "TxP5mSg6LTm6ThdHBMOa4azsK7Kbb0h6XxMXG1Qh3tArjieXmHB6HH3/PvOUkKuHtzmd+mTw/xFi31zHOvVQqW1xCtRaLHJO0Tn6SSucXlAi+11T3PEydukvdeebnG7TCfI8xEkyMyAv"
            + "PrngBU7j+o448wO98woWtUDs9YfR8wv3mIfcytH+Hc7g8Zkdng59Q7/dZbLctL4l+m7F+bzi/1X0/V8=";
    }
}
