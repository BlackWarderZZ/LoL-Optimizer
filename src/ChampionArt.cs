using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;

// Champion names, and portraits read from the files of the installed League client. Nothing is downloaded or written.
internal static class ChampionArt
{
    internal sealed class Champion
    {
        internal string Alias, Chinese, English, Japanese;
        internal int Id;
    }

    // alias,id,Chinese,English,Japanese. A champion missing here is shown under its alias, with the art of its base skin.
    private const string Table =
        "Annie,1,安妮,Annie,アニー;Olaf,2,奥拉夫,Olaf,オラフ;Galio,3,加里奥,Galio,ガリオ;TwistedFate,4,崔斯特,Twisted Fate,ツイステッド・フェイト;" +
        "XinZhao,5,赵信,Xin Zhao,シン・ジャオ;Urgot,6,厄加特,Urgot,アーゴット;Leblanc,7,乐芙兰,LeBlanc,ルブラン;Vladimir,8,弗拉基米尔,Vladimir,ブラッドミア;" +
        "FiddleSticks,9,费德提克,Fiddlesticks,フィドルスティックス;Kayle,10,凯尔,Kayle,ケイル;MasterYi,11,易,Master Yi,マスター・イー;Alistar,12,阿利斯塔,Alistar,アリスター;" +
        "Ryze,13,瑞兹,Ryze,ライズ;Sion,14,赛恩,Sion,サイオン;Sivir,15,希维尔,Sivir,シヴィア;Soraka,16,索拉卡,Soraka,ソラカ;" +
        "Teemo,17,提莫,Teemo,ティーモ;Tristana,18,崔丝塔娜,Tristana,トリスターナ;Warwick,19,沃里克,Warwick,ワーウィック;Nunu,20,努努和威朗普,Nunu & Willump,ヌヌ＆ウィルンプ;" +
        "MissFortune,21,厄运小姐,Miss Fortune,ミス・フォーチュン;Ashe,22,艾希,Ashe,アッシュ;Tryndamere,23,泰达米尔,Tryndamere,トリンダメア;Jax,24,贾克斯,Jax,ジャックス;" +
        "Morgana,25,莫甘娜,Morgana,モルガナ;Zilean,26,基兰,Zilean,ジリアン;Singed,27,辛吉德,Singed,シンジド;Evelynn,28,伊芙琳,Evelynn,イブリン;" +
        "Twitch,29,图奇,Twitch,トゥイッチ;Karthus,30,卡尔萨斯,Karthus,カーサス;Chogath,31,科加斯,Cho'Gath,チョ＝ガス;Amumu,32,阿木木,Amumu,アムム;" +
        "Rammus,33,拉莫斯,Rammus,ラムス;Anivia,34,艾尼维亚,Anivia,アニビア;Shaco,35,萨科,Shaco,シャコ;DrMundo,36,蒙多医生,Dr. Mundo,ドクター・ムンド;" +
        "Sona,37,娑娜,Sona,ソナ;Kassadin,38,卡萨丁,Kassadin,カサディン;Irelia,39,艾瑞莉娅,Irelia,イレリア;Janna,40,迦娜,Janna,ジャンナ;" +
        "Gangplank,41,普朗克,Gangplank,ガングプランク;Corki,42,库奇,Corki,コーキ;Karma,43,卡尔玛,Karma,カルマ;Taric,44,塔里克,Taric,タリック;" +
        "Veigar,45,维迦,Veigar,ベイガー;Trundle,48,特朗德尔,Trundle,トランドル;Swain,50,斯维因,Swain,スウェイン;Caitlyn,51,凯特琳,Caitlyn,ケイトリン;" +
        "Blitzcrank,53,布里茨,Blitzcrank,ブリッツクランク;Malphite,54,墨菲特,Malphite,マルファイト;Katarina,55,卡特琳娜,Katarina,カタリナ;Nocturne,56,魔腾,Nocturne,ノクターン;" +
        "Maokai,57,茂凯,Maokai,マオカイ;Renekton,58,雷克顿,Renekton,レネクトン;JarvanIV,59,嘉文四世,Jarvan IV,ジャーヴァンⅣ;Elise,60,伊莉丝,Elise,エリス;" +
        "Orianna,61,奥莉安娜,Orianna,オリアナ;MonkeyKing,62,孙悟空,Wukong,ウーコン;Brand,63,布兰德,Brand,ブランド;LeeSin,64,李青,Lee Sin,リー・シン;" +
        "Vayne,67,薇恩,Vayne,ヴェイン;Rumble,68,兰博,Rumble,ランブル;Cassiopeia,69,卡西奥佩娅,Cassiopeia,カシオペア;Skarner,72,斯卡纳,Skarner,スカーナー;" +
        "Heimerdinger,74,黑默丁格,Heimerdinger,ハイマーディンガー;Nasus,75,内瑟斯,Nasus,ナサス;Nidalee,76,奈德丽,Nidalee,ニダリー;Udyr,77,乌迪尔,Udyr,ウディア;" +
        "Poppy,78,波比,Poppy,ポッピー;Gragas,79,古拉加斯,Gragas,グラガス;Pantheon,80,潘森,Pantheon,パンテオン;Ezreal,81,伊泽瑞尔,Ezreal,エズリアル;" +
        "Mordekaiser,82,莫德凯撒,Mordekaiser,モルデカイザー;Yorick,83,约里克,Yorick,ヨリック;Akali,84,阿卡丽,Akali,アカリ;Kennen,85,凯南,Kennen,ケネン;" +
        "Garen,86,盖伦,Garen,ガレン;Leona,89,蕾欧娜,Leona,レオナ;Malzahar,90,玛尔扎哈,Malzahar,マルザハール;Talon,91,泰隆,Talon,タロン;" +
        "Riven,92,锐雯,Riven,リヴェン;KogMaw,96,克格莫,Kog'Maw,コグ＝マウ;Shen,98,慎,Shen,シェン;Lux,99,拉克丝,Lux,ラックス;" +
        "Xerath,101,泽拉斯,Xerath,ゼラス;Shyvana,102,希瓦娜,Shyvana,シヴァーナ;Ahri,103,阿狸,Ahri,アーリ;Graves,104,格雷福斯,Graves,グレイブス;" +
        "Fizz,105,菲兹,Fizz,フィズ;Volibear,106,沃利贝尔,Volibear,ボリベア;Rengar,107,雷恩加尔,Rengar,レンガー;Varus,110,韦鲁斯,Varus,ヴァルス;" +
        "Nautilus,111,诺提勒斯,Nautilus,ノーチラス;Viktor,112,维克托,Viktor,ビクター;Sejuani,113,瑟庄妮,Sejuani,セジュアニ;Fiora,114,菲奥娜,Fiora,フィオラ;" +
        "Ziggs,115,吉格斯,Ziggs,ジグス;Lulu,117,璐璐,Lulu,ルル;Draven,119,德莱文,Draven,ドレイヴン;Hecarim,120,赫卡里姆,Hecarim,ヘカリム;" +
        "Khazix,121,卡兹克,Kha'Zix,カ＝ジックス;Darius,122,德莱厄斯,Darius,ダリウス;Jayce,126,杰斯,Jayce,ジェイス;Lissandra,127,丽桑卓,Lissandra,リサンドラ;" +
        "Diana,131,黛安娜,Diana,ダイアナ;Quinn,133,奎因,Quinn,クイン;Syndra,134,辛德拉,Syndra,シンドラ;AurelionSol,136,奥瑞利安·索尔,Aurelion Sol,オレリオン・ソル;" +
        "Kayn,141,凯隐,Kayn,ケイン;Zoe,142,佐伊,Zoe,ゾーイ;Zyra,143,婕拉,Zyra,ザイラ;Kaisa,145,卡莎,Kai'Sa,カイ＝サ;" +
        "Seraphine,147,萨勒芬妮,Seraphine,セラフィーン;Gnar,150,纳尔,Gnar,ナー;Zac,154,扎克,Zac,ザック;Yasuo,157,亚索,Yasuo,ヤスオ;" +
        "Velkoz,161,维克兹,Vel'Koz,ヴェル＝コズ;Taliyah,163,塔莉垭,Taliyah,タリヤ;Camille,164,卡蜜尔,Camille,カミール;Akshan,166,阿克尚,Akshan,アクシャン;" +
        "Belveth,200,卑尔维斯,Bel'Veth,ベル＝ヴェス;Braum,201,布隆,Braum,ブラウム;Jhin,202,烬,Jhin,ジン;Kindred,203,千珏,Kindred,キンドレッド;" +
        "Zeri,221,泽丽,Zeri,ゼリ;Jinx,222,金克丝,Jinx,ジンクス;TahmKench,223,塔姆,Tahm Kench,タム・ケンチ;Briar,233,贝蕾亚,Briar,ブライアー;" +
        "Viego,234,佛耶戈,Viego,ヴィエゴ;Senna,235,赛娜,Senna,セナ;Lucian,236,卢锡安,Lucian,ルシアン;Zed,238,劫,Zed,ゼド;" +
        "Kled,240,克烈,Kled,クレッド;Ekko,245,艾克,Ekko,エコー;Qiyana,246,奇亚娜,Qiyana,キヤナ;Vi,254,蔚,Vi,ヴァイ;" +
        "Aatrox,266,亚托克斯,Aatrox,エイトロックス;Nami,267,娜美,Nami,ナミ;Azir,268,阿兹尔,Azir,アジール;Yuumi,350,悠米,Yuumi,ユーミ;" +
        "Samira,360,莎弥拉,Samira,サミーラ;Thresh,412,锤石,Thresh,スレッシュ;Illaoi,420,俄洛伊,Illaoi,イラオイ;RekSai,421,雷克塞,Rek'Sai,レク＝サイ;" +
        "Ivern,427,艾翁,Ivern,アイバーン;Kalista,429,卡莉丝塔,Kalista,カリスタ;Bard,432,巴德,Bard,バード;Rakan,497,洛,Rakan,ラカン;" +
        "Xayah,498,霞,Xayah,ザヤ;Ornn,516,奥恩,Ornn,オーン;Sylas,517,塞拉斯,Sylas,サイラス;Neeko,518,妮蔻,Neeko,ニーコ;" +
        "Aphelios,523,厄斐琉斯,Aphelios,アフェリオス;Rell,526,芮尔,Rell,レル;Pyke,555,派克,Pyke,パイク;Vex,711,薇古丝,Vex,ヴェックス;" +
        "Yone,777,永恩,Yone,ヨネ;Ambessa,799,安蓓萨,Ambessa,アンベッサ;Mel,800,梅尔,Mel,メル;Yunara,804,芸阿娜,Yunara,ユナラ;" +
        "Locke,805,洛克,Locke,ロック;Sett,875,瑟提,Sett,セト;Lillia,876,莉莉娅,Lillia,リリア;Gwen,887,格温,Gwen,グウェン;" +
        "Renata,888,烈娜塔 · 戈拉斯克,Renata Glasc,レナータ・グラスク;Aurora,893,阿萝拉,Aurora,オーロラ;Nilah,895,尼菈,Nilah,ニーラ;KSante,897,奎桑提,K'Sante,カ・サンテ;" +
        "Smolder,901,斯莫德,Smolder,スモルダー;Milio,902,米利欧,Milio,ミリオ;Zaahen,904,亚恒,Zaahen,ザーヘン;Hwei,910,彗,Hwei,フェイ;" +
        "Naafiri,950,纳亚菲利,Naafiri,ナフィーリ";

    private static readonly Dictionary<string, Champion> Known = Table.Split(';').Select(r => r.Split(',')).ToDictionary(r => r[0],
        r => new Champion { Alias = r[0], Id = Int32.Parse(r[1]), Chinese = r[2], English = r[3], Japanese = r[4] }, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Ready = new Dictionary<string, string>();

    internal static Champion Find(string alias)
    {
        Champion c;
        // Some modes use their own copies of champions: "Jade_Irelia".
        return Known.TryGetValue(alias, out c) || Known.TryGetValue(alias.Substring(alias.LastIndexOf('_') + 1), out c) ? c : new Champion { Alias = alias, Id = -1, Chinese = alias, English = alias, Japanese = alias };
    }

    // A square JPEG as a data address, or null. With `skin` at 0 or more the picture shows that skin; otherwise it is the small face.
    internal static string Portrait(string game, string alias, int skin)
    {
        if (String.IsNullOrEmpty(alias) || !alias.All(c => c < 128 && (Char.IsLetterOrDigit(c) || c == '_'))) return null;
        string key = game + "|" + alias + "|" + skin, done;
        lock (Ready) if (Ready.TryGetValue(key, out done)) return done;
        string picture = null;
        try
        {
            var champion = Find(alias);
            string tile = "assets/characters/" + alias + "/skins/{0}/images/" + alias + "_splash_tile_{1}.jpg", icon = "v1/champion-icons/" + champion.Id + ".png";
            byte[] art = null;
            bool face = false;
            if (skin > 0) art = Read(game, String.Format(tile, "skin" + skin.ToString("00"), skin));
            if (art == null && skin >= 0) art = Read(game, String.Format(tile, "base", 0));
            if (art == null && champion.Id > 0) { art = Read(game, icon); face = art != null; }
            if (art == null) art = Read(game, String.Format(tile, "base", 0));
            if (art != null) picture = Shrink(art, face ? new RectangleF(.06F, .06F, .88F, .88F) : new RectangleF(.17F, .04F, .66F, .66F), skin >= 0 ? 192 : 112);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        // A picture that could not be read is tried again later: the client may be updating.
        if (picture != null) lock (Ready) { if (Ready.Count > 60) Ready.Clear(); Ready[key] = picture; }
        return picture;
    }

    private static string Shrink(byte[] art, RectangleF part, int size)
    {
        using (var source = Image.FromStream(new MemoryStream(art)))
        using (var target = new Bitmap(size, size, PixelFormat.Format24bppRgb))
        using (var output = new MemoryStream())
        {
            using (var g = Graphics.FromImage(target))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(source, new Rectangle(0, 0, size, size), part.X * source.Width, part.Y * source.Height, part.Width * source.Width, part.Height * source.Height, GraphicsUnit.Pixel);
            }
            using (var quality = new EncoderParameters(1))
            {
                quality.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
                target.Save(output, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), quality);
            }
            return "data:image/jpeg;base64," + Convert.ToBase64String(output.ToArray());
        }
    }

    // The client sits beside the Game folder; WeGame adds a LeagueClient level.
    private static IEnumerable<string> Packages(string game)
    {
        string root = Path.GetDirectoryName(game.TrimEnd('\\', '/'));
        if (root == null) yield break;
        foreach (string level in new[] { "LeagueClient", "" })
        {
            string dir = Path.Combine(root, level, @"Plugins\rcp-be-lol-game-data");
            if (Directory.Exists(dir))
                foreach (string file in Directory.GetFiles(dir, "default-assets*.wad").OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)) yield return file;
        }
    }

    private static byte[] Read(string game, string name)
    {
        ulong hash = Hash("plugins/rcp-be-lol-game-data/global/default/" + name.ToLowerInvariant());
        foreach (string package in Packages(game))
        {
            byte[] found = ReadEntry(package, hash);
            if (found != null) return found;
        }
        return null;
    }

    // Package layout, version 3: "RW", version, 268 bytes of header, entry count, then 32-byte entries sorted by the hash of the path.
    internal static byte[] ReadEntry(string package, ulong hash)
    {
        using (var file = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess))
        using (var reader = new BinaryReader(file))
        {
            if (file.Length < 272 || reader.ReadByte() != 'R' || reader.ReadByte() != 'W' || reader.ReadByte() != 3) return null;
            file.Position = 268;
            long low = 0, high = reader.ReadUInt32() - 1L;
            if (272 + (high + 1) * 32 > file.Length) return null;
            while (low <= high)
            {
                long middle = (low + high) / 2;
                file.Position = 272 + middle * 32;
                ulong at = reader.ReadUInt64();
                if (at < hash) low = middle + 1;
                else if (at > hash) high = middle - 1;
                else
                {
                    uint offset = reader.ReadUInt32(), stored = reader.ReadUInt32(), size = reader.ReadUInt32();
                    // Pictures are stored as they are; a packed entry is of no use here.
                    if ((reader.ReadByte() & 15) != 0 || stored != size || size > 4 << 20 || offset + (long)size > file.Length) return null;
                    file.Position = offset;
                    return reader.ReadBytes((int)size);
                }
            }
        }
        return null;
    }

    // xxHash64 with seed 0, as the packages use for paths.
    internal static ulong Hash(string text)
    {
        const ulong A = 11400714785074694791, B = 14029467366897019727, C = 1609587929392839161, D = 9650029242287828579, E = 2870177450012600261;
        byte[] b = Encoding.UTF8.GetBytes(text);
        int n = b.Length, p = 0;
        ulong h;
        unchecked
        {
            if (n >= 32)
            {
                var v = new[] { A + B, B, 0UL, 0UL - A };
                for (; p <= n - 32; p += 32)
                    for (int k = 0; k < 4; k++) v[k] = Turn(v[k] + BitConverter.ToUInt64(b, p + k * 8) * B, 31) * A;
                h = Turn(v[0], 1) + Turn(v[1], 7) + Turn(v[2], 12) + Turn(v[3], 18);
                for (int k = 0; k < 4; k++) h = (h ^ Turn(v[k] * B, 31) * A) * A + D;
            }
            else h = E;
            h += (ulong)n;
            for (; p + 8 <= n; p += 8) h = Turn(h ^ Turn(BitConverter.ToUInt64(b, p) * B, 31) * A, 27) * A + D;
            if (p + 4 <= n) { h = Turn(h ^ BitConverter.ToUInt32(b, p) * A, 23) * B + C; p += 4; }
            for (; p < n; p++) h = Turn(h ^ b[p] * E, 11) * A;
            h ^= h >> 33; h *= B; h ^= h >> 29; h *= C; h ^= h >> 32;
        }
        return h;
    }

    private static ulong Turn(ulong x, int n) { return x << n | x >> 64 - n; }
}
