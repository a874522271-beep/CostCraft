using System.Globalization;
using System.Text.RegularExpressions;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Engine.Presets;
using Microsoft.Data.Sqlite;

namespace CostCraft.Persistence.Sqlite;

/// <summary>
/// Dual-database SQLite quota catalog repository:
/// 1. User writable catalog (%LOCALAPPDATA%\CostCraft\quotas.db) for built-in &amp; user/enterprise custom quotas.
/// 2. Official bundled read-only Guangdong 2018/2019 catalog (data\guangdong_2018_quotas.db).
/// </summary>
public sealed class SqliteQuotaCatalogRepository
{
    public string DatabasePath { get; }
    public string? StandardDatabasePath { get; }
    public bool HasStandardDatabase => !string.IsNullOrWhiteSpace(StandardDatabasePath) && File.Exists(StandardDatabasePath);

    public SqliteQuotaCatalogRepository(string? databasePath = null, string? standardDatabasePath = null)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            DatabasePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CostCraft",
                "quotas.db");
            StandardDatabasePath = string.IsNullOrWhiteSpace(standardDatabasePath)
                ? ResolveStandardQuotaDatabasePath()
                : standardDatabasePath;
        }
        else
        {
            DatabasePath = databasePath;
            StandardDatabasePath = string.IsNullOrWhiteSpace(standardDatabasePath)
                ? null
                : standardDatabasePath;
        }
    }

    public static string ResolveStandardQuotaDatabasePath()
    {
        var baseDirCandidate = Path.Combine(AppContext.BaseDirectory, "data", "guangdong_2018_quotas.db");
        if (File.Exists(baseDirCandidate))
            return baseDirCandidate;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 7 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "data", "guangdong_2018_quotas.db");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return baseDirCandidate;
    }

    public void EnsureInitialized()
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(DatabasePath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var conn = OpenConnection();
        EnsureSchema(conn);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM catalog_quotas;";
        var count = Convert.ToInt64(cmd.ExecuteScalar());
        if (count == 0)
        {
            UpsertBatch(SampleDataFactory.CreateBuiltInQuotaCatalog());
        }
    }

    public List<string> GetLibraries()
    {
        EnsureInitialized();
        var set = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>();

        if (HasStandardDatabase)
        {
            using var stdConn = OpenStandardReadOnlyConnection();
            CollectDistinctStrings(stdConn, "SELECT DISTINCT library_name FROM catalog_quotas ORDER BY library_name;", set, ordered);
        }

        using var userConn = OpenConnection();
        CollectDistinctStrings(userConn, "SELECT DISTINCT library_name FROM catalog_quotas ORDER BY library_name;", set, ordered);

        var result = new List<string> { "全部" };
        result.AddRange(ordered);
        return result;
    }

    public List<string> GetSpecialties(string? libraryName = null)
    {
        EnsureInitialized();
        var set = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>();
        var filterLib = !string.IsNullOrWhiteSpace(libraryName) && libraryName != "全部";

        using (var userConn = OpenConnection())
        {
            using var cmd = userConn.CreateCommand();
            cmd.CommandText = filterLib
                ? "SELECT DISTINCT specialty FROM catalog_quotas WHERE library_name = $lib ORDER BY specialty;"
                : "SELECT DISTINCT specialty FROM catalog_quotas ORDER BY specialty;";
            if (filterLib)
                cmd.Parameters.AddWithValue("$lib", libraryName!);
            ReadDistinctStrings(cmd, set, ordered);
        }

        if (HasStandardDatabase)
        {
            using var stdConn = OpenStandardReadOnlyConnection();
            using var cmd = stdConn.CreateCommand();
            cmd.CommandText = filterLib
                ? "SELECT DISTINCT specialty FROM catalog_quotas WHERE library_name = $lib ORDER BY specialty;"
                : "SELECT DISTINCT specialty FROM catalog_quotas ORDER BY specialty;";
            if (filterLib)
                cmd.Parameters.AddWithValue("$lib", libraryName!);
            ReadDistinctStrings(cmd, set, ordered);
        }

        var result = new List<string> { "全部" };
        result.AddRange(ordered);
        return result;
    }

    public int GetCount(string? libraryName = null)
    {
        EnsureInitialized();
        var filterLib = !string.IsNullOrWhiteSpace(libraryName) && libraryName != "全部";
        var total = 0;

        using (var userConn = OpenConnection())
        {
            using var cmd = userConn.CreateCommand();
            cmd.CommandText = filterLib
                ? "SELECT COUNT(1) FROM catalog_quotas WHERE library_name = $lib;"
                : "SELECT COUNT(1) FROM catalog_quotas;";
            if (filterLib)
                cmd.Parameters.AddWithValue("$lib", libraryName!);
            total += Convert.ToInt32(cmd.ExecuteScalar());
        }

        if (HasStandardDatabase)
        {
            using var stdConn = OpenStandardReadOnlyConnection();
            using var cmd = stdConn.CreateCommand();
            cmd.CommandText = filterLib
                ? "SELECT COUNT(1) FROM catalog_quotas WHERE library_name = $lib;"
                : "SELECT COUNT(1) FROM catalog_quotas;";
            if (filterLib)
                cmd.Parameters.AddWithValue("$lib", libraryName!);
            total += Convert.ToInt32(cmd.ExecuteScalar());
        }

        return total;
    }

    public QuotaCatalogEntry? FindByCode(string code, string? libraryName = null)
    {
        EnsureInitialized();
        var trimmed = code.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return null;

        var filterLib = !string.IsNullOrWhiteSpace(libraryName) && libraryName != "全部";

        using (var userConn = OpenConnection())
        {
            var found = FindByCodeInConnection(userConn, trimmed, filterLib ? libraryName : null);
            if (found is not null) return found;
        }

        if (HasStandardDatabase)
        {
            using var stdConn = OpenStandardReadOnlyConnection();
            return FindByCodeInConnection(stdConn, trimmed, filterLib ? libraryName : null);
        }

        return null;
    }

    public List<QuotaCatalogEntry> Search(
        string? keyword = null,
        string? specialty = null,
        string? libraryName = null,
        int limit = 200)
    {
        EnsureInitialized();
        var cappedLimit = Math.Clamp(limit, 1, 500);
        var results = new List<QuotaCatalogEntry>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // User DB entries first (custom/enterprise overrides take precedence)
        using (var userConn = OpenConnection())
        {
            var userHits = QueryFromConnection(userConn, keyword, specialty, libraryName, cappedLimit);
            foreach (var item in userHits)
            {
                var key = $"{item.LibraryName}|{item.Code}";
                if (seenKeys.Add(key))
                    results.Add(item);
            }
        }

        var remaining = cappedLimit - results.Count;
        if (remaining > 0 && HasStandardDatabase)
        {
            using var stdConn = OpenStandardReadOnlyConnection();
            var stdHits = QueryFromConnection(stdConn, keyword, specialty, libraryName, remaining + seenKeys.Count);
            foreach (var item in stdHits)
            {
                if (results.Count >= cappedLimit) break;
                var key = $"{item.LibraryName}|{item.Code}";
                if (seenKeys.Add(key))
                    results.Add(item);
            }
        }

        return results;
    }

    public QuotaCatalogEntry? FindAdjacentStepQuota(string baseCode, string? baseName = null)
    {
        EnsureInitialized();
        var trimmed = (baseCode ?? string.Empty).Trim();
        var match = Regex.Match(trimmed, @"^(.*-)(\d+)$");
        if (!match.Success || !int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
            return null;

        var prefix = match.Groups[1].Value;
        for (int delta = 1; delta <= 3; delta++)
        {
            var candidateCode = $"{prefix}{num + delta}";
            var candidate = FindByCode(candidateCode);
            if (candidate is null) continue;
            if (candidate.Name.Contains("每增", StringComparison.Ordinal) ||
                candidate.Name.Contains("每减", StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        // Fallback: search same prefix for step-increment with matching keyword (e.g. 运 / 汽车)
        if (!string.IsNullOrWhiteSpace(baseName))
        {
            var chapterPrefix = string.Join("-", trimmed.Split('-').Take(2));
            var candidates = Search(chapterPrefix, "全部", "全部", 200);
            foreach (var c in candidates)
            {
                if (!c.Name.Contains("每增", StringComparison.Ordinal)) continue;
                if ((baseName.Contains("汽车", StringComparison.Ordinal) && c.Name.Contains("汽车", StringComparison.Ordinal)) ||
                    (baseName.Contains("废料", StringComparison.Ordinal) && c.Name.Contains("废料", StringComparison.Ordinal)) ||
                    (baseName.Contains("土方", StringComparison.Ordinal) && c.Name.Contains("土方", StringComparison.Ordinal)))
                {
                    return c;
                }
            }
        }

        return null;
    }

    public List<QuotaCatalogEntry> SearchUserCustomQuotas(string? keyword = null, int limit = 200)
    {
        EnsureInitialized();
        var cappedLimit = Math.Clamp(limit, 1, 500);
        using var userConn = OpenConnection();
        return QueryFromConnection(userConn, keyword, null, null, cappedLimit);
    }

    public List<CatalogResourceEntry> SearchResources(string? keyword = null, ResourceCategory? category = null, int limit = 200)
    {
        EnsureInitialized();
        var cappedLimit = Math.Clamp(limit, 1, 500);
        var map = new Dictionary<string, CatalogResourceEntry>(StringComparer.OrdinalIgnoreCase);

        void CollectFromConn(SqliteConnection conn, int fetchLimit)
        {
            using var cmd = conn.CreateCommand();
            var conditions = new List<string>();
            if (!string.IsNullOrWhiteSpace(keyword))
            {
                conditions.Add("(resource_code LIKE $kw OR name LIKE $kw OR spec LIKE $kw)");
                cmd.Parameters.AddWithValue("$kw", $"%{keyword.Trim()}%");
            }
            if (category.HasValue)
            {
                conditions.Add("category = $cat");
                cmd.Parameters.AddWithValue("$cat", (int)category.Value);
            }

            var where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : string.Empty;
            cmd.CommandText =
                $"""
                 SELECT resource_code, MAX(name), MAX(spec), MAX(category), MAX(unit), MAX(base_price), MAX(market_price), COUNT(1)
                 FROM catalog_resources
                 {where}
                 GROUP BY resource_code
                 ORDER BY COUNT(1) DESC, resource_code
                 LIMIT $lim;
                 """;
            cmd.Parameters.AddWithValue("$lim", fetchLimit);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var rCode = reader.GetString(0);
                if (map.ContainsKey(rCode)) continue;
                map[rCode] = new CatalogResourceEntry
                {
                    ResourceCode = rCode,
                    Name = reader.GetString(1),
                    Spec = reader.GetString(2),
                    Category = (ResourceCategory)reader.GetInt32(3),
                    Unit = reader.GetString(4),
                    BasePrice = ParseDec(reader.GetString(5)),
                    MarketPrice = ParseDec(reader.GetString(6)),
                    UsageCount = reader.GetInt32(7)
                };
            }
        }

        using (var userConn = OpenConnection())
            CollectFromConn(userConn, cappedLimit);

        if (map.Count < cappedLimit && HasStandardDatabase)
        {
            using var stdConn = OpenStandardReadOnlyConnection();
            CollectFromConn(stdConn, cappedLimit);
        }

        return map.Values.Take(cappedLimit).ToList();
    }

    public List<QuotaCatalogEntry> SuggestQuotasForBoq(string? boqCode, string? boqName, string? unit = null, int limit = 60)
    {
        EnsureInitialized();
        var cappedLimit = Math.Clamp(limit, 1, 200);
        var tokens = ExtractEngineeringTokens(boqName);
        if (tokens.Count == 0 && string.IsNullOrWhiteSpace(boqCode))
            return Search(null, "全部", "全部", cappedLimit);

        var preferredPrefix = ResolveCodePrefixForBoq(boqCode);
        var scored = new Dictionary<string, (QuotaCatalogEntry Entry, int Score)>(StringComparer.OrdinalIgnoreCase);

        void ScoreCandidates(IEnumerable<QuotaCatalogEntry> items, int bonus)
        {
            foreach (var item in items)
            {
                var key = $"{item.LibraryName}|{item.Code}";
                var s = bonus;
                if (!string.IsNullOrEmpty(preferredPrefix) && item.Code.StartsWith(preferredPrefix, StringComparison.OrdinalIgnoreCase))
                    s += 30;
                if (!string.IsNullOrWhiteSpace(unit) && item.Unit.Contains(unit.Trim(), StringComparison.OrdinalIgnoreCase))
                    s += 10;

                foreach (var t in tokens)
                {
                    if (item.Name.Contains(t, StringComparison.OrdinalIgnoreCase))
                        s += t.Length >= 4 ? 40 : 20;
                }

                // Include companion haul/transport quotas for demolition or earthwork
                if ((boqName?.Contains("拆除", StringComparison.Ordinal) == true && item.Name.Contains("废料外运", StringComparison.Ordinal)) ||
                    (boqName?.Contains("土方", StringComparison.Ordinal) == true && item.Name.Contains("运土", StringComparison.Ordinal)))
                {
                    s += 25;
                }

                if (scored.TryGetValue(key, out var existing))
                {
                    if (s > existing.Score)
                        scored[key] = (item, s);
                }
                else
                {
                    scored[key] = (item, s);
                }
            }
        }

        // Exact token searches
        foreach (var token in tokens.Take(4))
            ScoreCandidates(Search(token, "全部", "全部", 50), 10);

        if (boqName?.Contains("拆除", StringComparison.Ordinal) == true)
            ScoreCandidates(Search("废料外运", "全部", "全部", 20), 15);
        if (boqName?.Contains("土方", StringComparison.Ordinal) == true)
            ScoreCandidates(Search("运土方", "全部", "全部", 20), 15);
        if (boqName?.Contains("混凝土", StringComparison.Ordinal) == true || boqName?.Contains("柱", StringComparison.Ordinal) == true || boqName?.Contains("梁", StringComparison.Ordinal) == true || boqName?.Contains("板", StringComparison.Ordinal) == true)
            ScoreCandidates(Search("模板", "全部", "全部", 15), 5);

        return scored.Values
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Entry.Code, StringComparer.OrdinalIgnoreCase)
            .Take(cappedLimit)
            .Select(x => x.Entry)
            .ToList();
    }

    private static List<string> ExtractEngineeringTokens(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return [];
        var clean = Regex.Replace(name, @"[\(\)（）\[\]、，。/\-0-9a-zA-Z\s]+", " ").Trim();
        var knownKeywords = new[]
        {
            "钢筋混凝土", "构件拆除", "拆除", "混凝土", "现浇", "预制", "矩形柱", "圆形柱", "构造柱",
            "基础梁", "矩形梁", "有梁板", "无梁板", "平板", "楼板", "直形墙", "剪力墙", "挡土墙",
            "挖一般土方", "挖基坑土方", "挖沟槽土方", "平整场地", "余方弃置", "回填方", "土方",
            "砌筑", "实心砖墙", "空心砖", "砌块", "防水", "卷材", "涂膜", "保温", "找平层",
            "抹灰", "块料面层", "块料", "天棚吊顶", "吊顶", "涂料", "门窗", "钢筋", "植筋",
            "碳纤维", "加固", "钢结构", "钢柱", "钢梁", "管道", "电缆", "配管", "配线", "灯具"
        };

        var result = new List<string>();
        foreach (var kw in knownKeywords)
        {
            if (name.Contains(kw, StringComparison.Ordinal))
                result.Add(kw);
        }

        if (result.Count == 0 && clean.Length >= 2)
            result.Add(clean.Length > 6 ? clean[..6] : clean);

        return result.Distinct(StringComparer.Ordinal).ToList();
    }

    public List<(string LibraryName, string Specialty, string MinCode, int Count)> GetQuotaChapterTree(string? libraryName = null)
    {
        EnsureInitialized();
        var filterLib = !string.IsNullOrWhiteSpace(libraryName) && libraryName != "全部";
        var merged = new Dictionary<string, (string LibraryName, string Specialty, string MinCode, int Count)>(StringComparer.Ordinal);

        void Collect(SqliteConnection conn)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = filterLib
                ? "SELECT library_name, specialty, MIN(code), COUNT(1) FROM catalog_quotas WHERE library_name = $lib GROUP BY library_name, specialty;"
                : "SELECT library_name, specialty, MIN(code), COUNT(1) FROM catalog_quotas GROUP BY library_name, specialty;";
            if (filterLib)
                cmd.Parameters.AddWithValue("$lib", libraryName!);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var lib = reader.GetString(0);
                var spec = reader.GetString(1);
                var minCode = reader.GetString(2);
                var cnt = reader.GetInt32(3);
                var key = $"{lib}|{spec}";
                if (merged.TryGetValue(key, out var existing))
                    merged[key] = (lib, spec, existing.MinCode, existing.Count + cnt);
                else
                    merged[key] = (lib, spec, minCode, cnt);
            }
        }

        if (HasStandardDatabase)
        {
            using var stdConn = OpenStandardReadOnlyConnection();
            Collect(stdConn);
        }
        using (var userConn = OpenConnection())
            Collect(userConn);

        return merged.Values
            .OrderBy(x => x.LibraryName, StringComparer.Ordinal)
            .ThenBy(x => ExtractNaturalSortTuple(x.MinCode))
            .ThenBy(x => x.Specialty, StringComparer.Ordinal)
            .ToList();
    }

    private static (string Prefix, int Num1, int Num2) ExtractNaturalSortTuple(string code)
    {
        var m = Regex.Match(code ?? string.Empty, @"^([A-Za-z]+)(\d+)(?:-(\d+))?");
        if (!m.Success) return (code ?? string.Empty, int.MaxValue, int.MaxValue);
        var pfx = m.Groups[1].Value;
        int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n1);
        int.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n2);
        return (pfx, n1, n2);
    }

    private static string ResolveCodePrefixForBoq(string? boqCode)
    {
        if (string.IsNullOrWhiteSpace(boqCode) || boqCode.Length < 2) return string.Empty;
        return boqCode[..2] switch
        {
            "01" => "A1-",
            "03" => "C",
            "04" => "D",
            "05" => "E",
            _ => string.Empty
        };
    }

    public void UpsertBatch(IEnumerable<QuotaCatalogEntry> entries)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(DatabasePath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var conn = OpenConnection();
        EnsureSchema(conn);
        using var tx = conn.BeginTransaction();

        foreach (var entry in entries)
        {
            Guid existingId = Guid.Empty;
            using (var findCmd = conn.CreateCommand())
            {
                findCmd.Transaction = tx;
                findCmd.CommandText = "SELECT id FROM catalog_quotas WHERE code = $code AND library_name = $lib LIMIT 1;";
                findCmd.Parameters.AddWithValue("$code", entry.Code);
                findCmd.Parameters.AddWithValue("$lib", entry.LibraryName);
                var obj = findCmd.ExecuteScalar();
                if (obj is string s && Guid.TryParse(s, out var parsed))
                    existingId = parsed;
            }

            if (existingId != Guid.Empty)
            {
                entry.Id = existingId;
                using var delRes = conn.CreateCommand();
                delRes.Transaction = tx;
                delRes.CommandText = "DELETE FROM catalog_resources WHERE catalog_quota_id = $id;";
                delRes.Parameters.AddWithValue("$id", existingId.ToString());
                delRes.ExecuteNonQuery();

                using var delQ = conn.CreateCommand();
                delQ.Transaction = tx;
                delQ.CommandText = "DELETE FROM catalog_quotas WHERE id = $id;";
                delQ.Parameters.AddWithValue("$id", existingId.ToString());
                delQ.ExecuteNonQuery();
            }

            using (var insQ = conn.CreateCommand())
            {
                insQ.Transaction = tx;
                insQ.CommandText =
                    """
                    INSERT INTO catalog_quotas (id, library_name, specialty, code, name, unit, management_fee_base, default_mgmt_rate, default_profit_rate, default_risk_rate)
                    VALUES ($id, $lib, $spec, $code, $name, $unit, $base, $mr, $pr, $rr);
                    """;
                insQ.Parameters.AddWithValue("$id", entry.Id.ToString());
                insQ.Parameters.AddWithValue("$lib", entry.LibraryName);
                insQ.Parameters.AddWithValue("$spec", entry.Specialty);
                insQ.Parameters.AddWithValue("$code", entry.Code);
                insQ.Parameters.AddWithValue("$name", entry.Name);
                insQ.Parameters.AddWithValue("$unit", entry.Unit);
                insQ.Parameters.AddWithValue("$base", (int)entry.ManagementFeeBase);
                insQ.Parameters.AddWithValue("$mr", entry.DefaultManagementRate.ToString(CultureInfo.InvariantCulture));
                insQ.Parameters.AddWithValue("$pr", entry.DefaultProfitRate.ToString(CultureInfo.InvariantCulture));
                insQ.Parameters.AddWithValue("$rr", entry.DefaultRiskRate.ToString(CultureInfo.InvariantCulture));
                insQ.ExecuteNonQuery();
            }

            var idx = 0;
            foreach (var r in entry.Resources)
            {
                idx++;
                using var insR = conn.CreateCommand();
                insR.Transaction = tx;
                insR.CommandText =
                    """
                    INSERT INTO catalog_resources (catalog_quota_id, sort_order, resource_code, name, spec, category, unit, consumption, base_price, market_price)
                    VALUES ($qid, $sort, $rcode, $name, $spec, $cat, $unit, $cons, $bp, $mp);
                    """;
                insR.Parameters.AddWithValue("$qid", entry.Id.ToString());
                insR.Parameters.AddWithValue("$sort", idx);
                insR.Parameters.AddWithValue("$rcode", r.ResourceCode);
                insR.Parameters.AddWithValue("$name", r.Name);
                insR.Parameters.AddWithValue("$spec", r.Spec);
                insR.Parameters.AddWithValue("$cat", (int)r.Category);
                insR.Parameters.AddWithValue("$unit", r.Unit);
                insR.Parameters.AddWithValue("$cons", r.Consumption.ToString(CultureInfo.InvariantCulture));
                insR.Parameters.AddWithValue("$bp", r.BasePrice.ToString(CultureInfo.InvariantCulture));
                insR.Parameters.AddWithValue("$mp", r.MarketPrice.ToString(CultureInfo.InvariantCulture));
                insR.ExecuteNonQuery();
            }
        }

        tx.Commit();
    }

    public void Delete(Guid id)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        using (var delR = conn.CreateCommand())
        {
            delR.Transaction = tx;
            delR.CommandText = "DELETE FROM catalog_resources WHERE catalog_quota_id = $id;";
            delR.Parameters.AddWithValue("$id", id.ToString());
            delR.ExecuteNonQuery();
        }
        using (var delQ = conn.CreateCommand())
        {
            delQ.Transaction = tx;
            delQ.CommandText = "DELETE FROM catalog_quotas WHERE id = $id;";
            delQ.Parameters.AddWithValue("$id", id.ToString());
            delQ.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static QuotaCatalogEntry? FindByCodeInConnection(SqliteConnection conn, string code, string? libraryName)
    {
        using var cmd = conn.CreateCommand();
        if (!string.IsNullOrWhiteSpace(libraryName))
        {
            cmd.CommandText =
                """
                SELECT id, library_name, specialty, code, name, unit, management_fee_base, default_mgmt_rate, default_profit_rate, default_risk_rate
                FROM catalog_quotas
                WHERE LOWER(code) = LOWER($code) AND library_name = $lib
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("$lib", libraryName);
        }
        else
        {
            cmd.CommandText =
                """
                SELECT id, library_name, specialty, code, name, unit, management_fee_base, default_mgmt_rate, default_profit_rate, default_risk_rate
                FROM catalog_quotas
                WHERE LOWER(code) = LOWER($code)
                LIMIT 1;
                """;
        }
        cmd.Parameters.AddWithValue("$code", code);

        var entries = new List<QuotaCatalogEntry>();
        var map = new Dictionary<Guid, QuotaCatalogEntry>();
        using (var reader = cmd.ExecuteReader())
        {
            if (reader.Read())
            {
                var entry = MapQuotaEntry(reader);
                entries.Add(entry);
                map[entry.Id] = entry;
            }
        }

        LoadResourcesForEntries(conn, map);
        return entries.FirstOrDefault();
    }

    private static List<QuotaCatalogEntry> QueryFromConnection(
        SqliteConnection conn,
        string? keyword,
        string? specialty,
        string? libraryName,
        int limit)
    {
        var entries = new List<QuotaCatalogEntry>();
        var map = new Dictionary<Guid, QuotaCatalogEntry>();

        using (var cmd = conn.CreateCommand())
        {
            var conditions = new List<string>();
            if (!string.IsNullOrWhiteSpace(libraryName) && libraryName != "全部")
            {
                conditions.Add("library_name = $lib");
                cmd.Parameters.AddWithValue("$lib", libraryName);
            }
            if (!string.IsNullOrWhiteSpace(specialty) && specialty != "全部")
            {
                conditions.Add("specialty = $spec");
                cmd.Parameters.AddWithValue("$spec", specialty);
            }
            if (!string.IsNullOrWhiteSpace(keyword))
            {
                conditions.Add("(code LIKE $kw OR name LIKE $kw)");
                cmd.Parameters.AddWithValue("$kw", $"%{keyword.Trim()}%");
            }

            var where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : string.Empty;
            cmd.CommandText =
                $"""
                 SELECT id, library_name, specialty, code, name, unit, management_fee_base, default_mgmt_rate, default_profit_rate, default_risk_rate
                 FROM catalog_quotas
                 {where}
                 ORDER BY library_name, specialty, code
                 LIMIT $lim;
                 """;
            cmd.Parameters.AddWithValue("$lim", limit);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var entry = MapQuotaEntry(reader);
                entries.Add(entry);
                map[entry.Id] = entry;
            }
        }

        LoadResourcesForEntries(conn, map);
        return entries;
    }

    private static void LoadResourcesForEntries(SqliteConnection conn, Dictionary<Guid, QuotaCatalogEntry> map)
    {
        if (map.Count == 0) return;

        var idStrings = map.Keys.Select(id => id.ToString()).ToList();
        const int chunkSize = 200;
        for (int offset = 0; offset < idStrings.Count; offset += chunkSize)
        {
            var chunk = idStrings.Skip(offset).Take(chunkSize).ToList();
            using var cmd = conn.CreateCommand();
            var paramNames = new List<string>(chunk.Count);
            for (int i = 0; i < chunk.Count; i++)
            {
                var pName = $"$id{i}";
                paramNames.Add(pName);
                cmd.Parameters.AddWithValue(pName, chunk[i]);
            }

            cmd.CommandText =
                $"""
                 SELECT catalog_quota_id, resource_code, name, spec, category, unit, consumption, base_price, market_price
                 FROM catalog_resources
                 WHERE catalog_quota_id IN ({string.Join(",", paramNames)})
                 ORDER BY sort_order;
                 """;

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!Guid.TryParse(reader.GetString(0), out var qid) || !map.TryGetValue(qid, out var entry))
                    continue;

                entry.Resources.Add(new QuotaCatalogResource
                {
                    ResourceCode = reader.GetString(1),
                    Name = reader.GetString(2),
                    Spec = reader.GetString(3),
                    Category = (ResourceCategory)reader.GetInt32(4),
                    Unit = reader.GetString(5),
                    Consumption = ParseDec(reader.GetString(6)),
                    BasePrice = ParseDec(reader.GetString(7)),
                    MarketPrice = ParseDec(reader.GetString(8))
                });
            }
        }
    }

    private static QuotaCatalogEntry MapQuotaEntry(SqliteDataReader reader) => new()
    {
        Id = Guid.Parse(reader.GetString(0)),
        LibraryName = reader.GetString(1),
        Specialty = reader.GetString(2),
        Code = reader.GetString(3),
        Name = reader.GetString(4),
        Unit = reader.GetString(5),
        ManagementFeeBase = (ManagementFeeBase)reader.GetInt32(6),
        DefaultManagementRate = ParseDec(reader.GetString(7)),
        DefaultProfitRate = ParseDec(reader.GetString(8)),
        DefaultRiskRate = ParseDec(reader.GetString(9))
    };

    private static void CollectDistinctStrings(SqliteConnection conn, string sql, HashSet<string> seen, List<string> target)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        ReadDistinctStrings(cmd, seen, target);
    }

    private static void ReadDistinctStrings(SqliteCommand cmd, HashSet<string> seen, List<string> target)
    {
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var val = reader.GetString(0);
            if (!string.IsNullOrWhiteSpace(val) && seen.Add(val))
                target.Add(val);
        }
    }

    private SqliteConnection OpenConnection()
    {
        var connString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
        var conn = new SqliteConnection(connString);
        conn.Open();
        return conn;
    }

    private SqliteConnection OpenStandardReadOnlyConnection()
    {
        var connString = new SqliteConnectionStringBuilder
        {
            DataSource = StandardDatabasePath!,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();
        var conn = new SqliteConnection(connString);
        conn.Open();
        return conn;
    }

    private static void EnsureSchema(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            CREATE TABLE IF NOT EXISTS catalog_quotas (
                id TEXT PRIMARY KEY,
                library_name TEXT NOT NULL,
                specialty TEXT NOT NULL,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                unit TEXT NOT NULL,
                management_fee_base INTEGER NOT NULL,
                default_mgmt_rate TEXT NOT NULL,
                default_profit_rate TEXT NOT NULL,
                default_risk_rate TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS catalog_resources (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                catalog_quota_id TEXT NOT NULL,
                sort_order INTEGER NOT NULL,
                resource_code TEXT NOT NULL,
                name TEXT NOT NULL,
                spec TEXT NOT NULL,
                category INTEGER NOT NULL,
                unit TEXT NOT NULL,
                consumption TEXT NOT NULL,
                base_price TEXT NOT NULL,
                market_price TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_cq_lib_spec_code ON catalog_quotas(library_name, specialty, code);
            CREATE INDEX IF NOT EXISTS idx_cq_code ON catalog_quotas(code);
            CREATE INDEX IF NOT EXISTS idx_cr_qid ON catalog_resources(catalog_quota_id, sort_order);
            """;
        cmd.ExecuteNonQuery();
    }

    private static decimal ParseDec(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0m;
}
