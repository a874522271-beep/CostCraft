using CostCraft.Domain.Models;
using Microsoft.Data.Sqlite;

namespace CostCraft.Persistence.Sqlite;

/// <summary>
/// Read-only repository for standard BOQ items (13清单 GB50500-2013 & 24清单 GB/T50854-2024)
/// stored in data\boq_standards.db.
/// </summary>
public sealed class SqliteBoqCatalogRepository
{
    public string DatabasePath { get; }

    public SqliteBoqCatalogRepository(string? databasePath = null)
    {
        DatabasePath = string.IsNullOrWhiteSpace(databasePath)
            ? ResolveDefaultDatabasePath()
            : databasePath;
    }

    public static string ResolveDefaultDatabasePath()
    {
        var baseDirCandidate = Path.Combine(AppContext.BaseDirectory, "data", "boq_standards.db");
        if (File.Exists(baseDirCandidate))
            return baseDirCandidate;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 7 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "data", "boq_standards.db");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return baseDirCandidate;
    }

    public bool IsAvailable => File.Exists(DatabasePath);

    public IReadOnlyList<string> GetStandardVersions() => ["24清单", "13清单", "全部"];

    public List<string> GetSpecialties(string? standardVersion = null)
    {
        var result = new List<string> { "全部" };
        if (!IsAvailable) return result;

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        if (!string.IsNullOrWhiteSpace(standardVersion) && standardVersion != "全部")
        {
            cmd.CommandText = "SELECT DISTINCT specialty FROM standard_boq_items WHERE standard_version = $ver ORDER BY specialty;";
            cmd.Parameters.AddWithValue("$ver", standardVersion);
        }
        else
        {
            cmd.CommandText = "SELECT DISTINCT specialty FROM standard_boq_items ORDER BY specialty;";
        }

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            result.Add(reader.GetString(0));
        return result;
    }

    public List<string> GetChapters(string? standardVersion = null, string? specialty = null)
    {
        var result = new List<string> { "全部" };
        if (!IsAvailable) return result;

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var conditions = new List<string>();
        if (!string.IsNullOrWhiteSpace(standardVersion) && standardVersion != "全部")
        {
            conditions.Add("standard_version = $ver");
            cmd.Parameters.AddWithValue("$ver", standardVersion);
        }
        if (!string.IsNullOrWhiteSpace(specialty) && specialty != "全部")
        {
            conditions.Add("specialty = $spec");
            cmd.Parameters.AddWithValue("$spec", specialty);
        }

        var where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : string.Empty;
        cmd.CommandText = $"SELECT DISTINCT chapter_name FROM standard_boq_items {where} ORDER BY appendix_code, chapter_name;";

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var val = reader.GetString(0);
            if (!string.IsNullOrWhiteSpace(val))
                result.Add(val);
        }
        return result;
    }

    public List<StandardBoqEntry> Search(
        string? standardVersion = null,
        string? specialty = null,
        string? chapter = null,
        string? keyword = null,
        int limit = 250)
    {
        var items = new List<StandardBoqEntry>();
        if (!IsAvailable) return items;

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var conditions = new List<string>();

        if (!string.IsNullOrWhiteSpace(standardVersion) && standardVersion != "全部")
        {
            conditions.Add("standard_version = $ver");
            cmd.Parameters.AddWithValue("$ver", standardVersion);
        }
        if (!string.IsNullOrWhiteSpace(specialty) && specialty != "全部")
        {
            conditions.Add("specialty = $spec");
            cmd.Parameters.AddWithValue("$spec", specialty);
        }
        if (!string.IsNullOrWhiteSpace(chapter) && chapter != "全部")
        {
            conditions.Add("chapter_name = $chap");
            cmd.Parameters.AddWithValue("$chap", chapter);
        }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            conditions.Add("(code LIKE $kw OR name LIKE $kw OR feature_template LIKE $kw)");
            cmd.Parameters.AddWithValue("$kw", $"%{keyword.Trim()}%");
        }

        var where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : string.Empty;
        cmd.CommandText =
            $"""
             SELECT id, standard_version, specialty, appendix_code, chapter_name, section_name, code, name, feature_template, unit, calc_rule, work_content
             FROM standard_boq_items
             {where}
             ORDER BY standard_version DESC, code
             LIMIT $lim;
             """;
        cmd.Parameters.AddWithValue("$lim", limit);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new StandardBoqEntry
            {
                Id = reader.GetInt64(0),
                StandardVersion = reader.GetString(1),
                Specialty = reader.GetString(2),
                AppendixCode = reader.GetString(3),
                ChapterName = reader.GetString(4),
                SectionName = reader.GetString(5),
                Code = reader.GetString(6),
                Name = reader.GetString(7),
                FeatureTemplate = reader.GetString(8),
                Unit = NormalizeUnit(reader.GetString(6), reader.GetString(9)),
                CalcRule = reader.GetString(10),
                WorkContent = reader.GetString(11)
            });
        }

        return items;
    }

    public sealed class BoqCatalogTreeNodeInfo
    {
        public string StandardVersion { get; set; } = string.Empty;
        public string CodePrefix { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public int ItemCount { get; set; }
        public bool IsExpandedByDefault { get; set; }
        public List<BoqCatalogTreeNodeInfo> Children { get; set; } = new();
    }

    public List<BoqCatalogTreeNodeInfo> BuildHierarchyTree(string? standardVersion = "24清单")
    {
        var result = new List<BoqCatalogTreeNodeInfo>();
        if (!IsAvailable) return result;

        using var conn = OpenConnection();

        void AppendVersionTree(string ver, string suffixLabel, bool expandFirst, HashSet<string>? existingPrefixes2 = null)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                """
                SELECT SUBSTR(code, 1, 2) AS p2, SUBSTR(code, 1, 4) AS p4, COUNT(1)
                FROM standard_boq_items
                WHERE standard_version = $ver AND LENGTH(code) >= 4
                GROUP BY p2, p4
                ORDER BY p4;
                """;
            cmd.Parameters.AddWithValue("$ver", ver);

            var byP2 = new Dictionary<string, BoqCatalogTreeNodeInfo>(StringComparer.Ordinal);
            var orderP2 = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var p2 = reader.GetString(0);
                var p4 = reader.GetString(1);
                var cnt = reader.GetInt32(2);
                if (existingPrefixes2 is not null && existingPrefixes2.Contains(p2))
                    continue;

                if (!byP2.TryGetValue(p2, out var root))
                {
                    var rootName = ResolveSpecialtyName(p2);
                    if (!string.IsNullOrEmpty(suffixLabel))
                        rootName += suffixLabel;

                    root = new BoqCatalogTreeNodeInfo
                    {
                        StandardVersion = ver,
                        CodePrefix = p2,
                        DisplayName = rootName,
                        IsExpandedByDefault = expandFirst && result.Count == 0 && orderP2.Count == 0
                    };
                    byP2[p2] = root;
                    orderP2.Add(p2);
                }

                root.ItemCount += cnt;
                root.Children.Add(new BoqCatalogTreeNodeInfo
                {
                    StandardVersion = ver,
                    CodePrefix = p4,
                    DisplayName = ResolveChapterName(ver, p4),
                    ItemCount = cnt
                });
            }

            foreach (var p2 in orderP2)
                result.Add(byP2[p2]);
        }

        if (string.Equals(standardVersion, "24清单", StringComparison.Ordinal))
        {
            AppendVersionTree("24清单", string.Empty, expandFirst: true);
            // Supplement 安装/市政 from 13清单 collapsed below 建筑装饰工程 so multi-specialty access matches GCCP
            AppendVersionTree("13清单", " (13规范)", expandFirst: false, existingPrefixes2: ["01"]);
        }
        else if (string.Equals(standardVersion, "13清单", StringComparison.Ordinal))
        {
            AppendVersionTree("13清单", string.Empty, expandFirst: true);
        }
        else
        {
            AppendVersionTree("24清单", " (24清单)", expandFirst: true);
            AppendVersionTree("13清单", " (13清单)", expandFirst: false);
        }

        return result;
    }

    public List<StandardBoqEntry> SearchByCodePrefix(
        string? standardVersion = null,
        string? codePrefix = null,
        string? keyword = null,
        int limit = 500)
    {
        var items = new List<StandardBoqEntry>();
        if (!IsAvailable) return items;

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var conditions = new List<string>();

        if (!string.IsNullOrWhiteSpace(standardVersion) && standardVersion != "全部")
        {
            conditions.Add("standard_version = $ver");
            cmd.Parameters.AddWithValue("$ver", standardVersion);
        }
        if (!string.IsNullOrWhiteSpace(codePrefix))
        {
            conditions.Add("code LIKE $pfx");
            cmd.Parameters.AddWithValue("$pfx", $"{codePrefix.Trim()}%");
        }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            conditions.Add("(code LIKE $kw OR name LIKE $kw OR feature_template LIKE $kw)");
            cmd.Parameters.AddWithValue("$kw", $"%{keyword.Trim()}%");
        }

        var where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : string.Empty;
        cmd.CommandText =
            $"""
             SELECT id, standard_version, specialty, appendix_code, chapter_name, section_name, code, name, feature_template, unit, calc_rule, work_content
             FROM standard_boq_items
             {where}
             ORDER BY code ASC, standard_version DESC
             LIMIT $lim;
             """;
        cmd.Parameters.AddWithValue("$lim", Math.Clamp(limit, 1, 1500));

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var code = reader.GetString(6);
            items.Add(new StandardBoqEntry
            {
                Id = reader.GetInt64(0),
                StandardVersion = reader.GetString(1),
                Specialty = reader.GetString(2),
                AppendixCode = reader.GetString(3),
                ChapterName = reader.GetString(4),
                SectionName = reader.GetString(5),
                Code = code,
                Name = reader.GetString(7),
                FeatureTemplate = reader.GetString(8),
                Unit = NormalizeUnit(code, reader.GetString(9)),
                CalcRule = reader.GetString(10),
                WorkContent = reader.GetString(11)
            });
        }

        return items;
    }

    public static string NormalizeUnit(string code, string raw)
    {
        var u = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(u)) return string.Empty;
        u = u.Replace("㎡", "m2", StringComparison.Ordinal)
             .Replace("m²", "m2", StringComparison.Ordinal)
             .Replace("m³", "m3", StringComparison.Ordinal);
        if (u.Equals("m\"", StringComparison.OrdinalIgnoreCase) || u.Contains('\"'))
        {
            var p4 = code.Length >= 4 ? code[..4] : string.Empty;
            var areaChapters = p4 is "0108" or "0109" or "0110" or "0111" or "0112" or "0113" or "0114" or "0115" or "0116" or "0117";
            if (u.StartsWith('m'))
                return areaChapters ? "m2" : "m3";
            return u.Replace("\"", string.Empty, StringComparison.Ordinal);
        }
        return u;
    }

    public static string ResolveSpecialtyName(string prefix2) => prefix2 switch
    {
        "01" => "建筑装饰工程",
        "02" => "仿古建筑工程",
        "03" => "安装工程",
        "04" => "市政工程",
        "05" => "园林绿化工程",
        "06" => "矿山工程",
        "07" => "构筑物工程",
        "08" => "城市轨道交通工程",
        _ => $"工程 ({prefix2})"
    };

    public static string ResolveChapterName(string standardVersion, string prefix4) => prefix4 switch
    {
        "0101" => "土石方工程",
        "0102" => "地基处理与边坡支护工程",
        "0103" => "桩基工程",
        "0104" => "砌筑工程",
        "0105" => "混凝土及钢筋混凝土工程",
        "0106" => "金属结构工程",
        "0107" => "木结构工程",
        "0108" => "门窗工程",
        "0109" => "屋面及防水工程",
        "0110" => "保温、隔热、防腐工程",
        "0111" => "楼地面装饰工程",
        "0112" => "墙、柱面装饰与隔断、幕墙工程",
        "0113" => "天棚工程",
        "0114" => "油漆、涂料、裱糊工程",
        "0115" => "其他装饰工程",
        "0116" => standardVersion == "24清单" ? "措施项目" : "拆除工程",
        "0117" => "措施项目",
        "0301" => "机械设备安装工程",
        "0302" => "热力设备安装工程",
        "0303" => "静置设备与工艺金属结构安装",
        "0304" => "电气设备安装工程",
        "0305" => "建筑智能化工程",
        "0306" => "自动化控制仪表安装工程",
        "0307" => "通风空调工程",
        "0308" => "工业管道工程",
        "0309" => "消防工程",
        "0310" => "给排水、采暖、燃气工程",
        "0311" => "通信设备及线路工程",
        "0312" => "刷油、防腐蚀、绝热工程",
        "0313" => "安装措施项目",
        "0401" => "土石方工程",
        "0402" => "道路工程",
        "0403" => "桥涵工程",
        "0404" => "隧道工程",
        "0405" => "管网工程",
        "0406" => "水处理工程",
        "0407" => "生活垃圾处理工程",
        "0408" => "路灯工程",
        "0409" => "市政钢筋工程",
        "0410" => "市政拆除工程",
        "0411" => "市政措施项目",
        "0413" => "其他措施项目",
        _ => $"章节 {prefix4}"
    };

    public int GetCount(string? standardVersion = null)
    {
        if (!IsAvailable) return 0;

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        if (!string.IsNullOrWhiteSpace(standardVersion) && standardVersion != "全部")
        {
            cmd.CommandText = "SELECT COUNT(1) FROM standard_boq_items WHERE standard_version = $ver;";
            cmd.Parameters.AddWithValue("$ver", standardVersion);
        }
        else
        {
            cmd.CommandText = "SELECT COUNT(1) FROM standard_boq_items;";
        }

        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private SqliteConnection OpenConnection()
    {
        var connString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();
        var conn = new SqliteConnection(connString);
        conn.Open();
        return conn;
    }
}
