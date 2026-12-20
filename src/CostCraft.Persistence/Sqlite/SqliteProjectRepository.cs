using System.Globalization;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using Microsoft.Data.Sqlite;

namespace CostCraft.Persistence.Sqlite;

/// <summary>
/// Persists a full CostProject hierarchy into a single self-contained .cost SQLite database file.
/// </summary>
public sealed class SqliteProjectRepository
{
    private const string SchemaVersion = "1.0";

    public void Save(CostProject project, string filePath)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("工程文件路径不能为空", nameof(filePath));

        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        project.UpdatedAt = DateTime.UtcNow;
        PricingEngine.RecalculateProject(project);

        var connString = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();

        using var conn = new SqliteConnection(connString);
        conn.Open();
        using var tx = conn.BeginTransaction();
        EnsureSchema(conn, tx);
        ClearExistingData(conn, tx);

        ExecuteNonQuery(conn, tx,
            "INSERT INTO meta_info (key, value) VALUES ($k, $v);",
            ("$k", "schema_version"), ("$v", SchemaVersion));
        ExecuteNonQuery(conn, tx,
            "INSERT INTO meta_info (key, value) VALUES ($k, $v);",
            ("$k", "app"), ("$v", "CostCraft"));

        ExecuteNonQuery(conn, tx,
            """
            INSERT INTO projects (id, code, name, standard_name, standard_version, compilation_type, region_name, owner_unit, preparing_unit, tax_mode, vat_rate, building_area, prepared_by, created_at, updated_at)
            VALUES ($id, $code, $name, $std, $sver, $ctype, $region, $owner, $punit, $tax, $vat, $area, $prep, $ca, $ua);
            """,
            ("$id", project.Id.ToString()),
            ("$code", project.Code),
            ("$name", project.Name),
            ("$std", project.StandardName),
            ("$sver", (int)project.StandardVersion),
            ("$ctype", (int)project.CompilationType),
            ("$region", project.RegionName),
            ("$owner", project.OwnerUnit),
            ("$punit", project.PreparingUnit),
            ("$tax", (int)project.TaxMode),
            ("$vat", Dec(project.VatRate)),
            ("$area", Dec(project.BuildingArea)),
            ("$prep", project.PreparedBy),
            ("$ca", project.CreatedAt.ToString("O")),
            ("$ua", project.UpdatedAt.ToString("O")));

        var singleIndex = 0;
        foreach (var single in project.SingleProjects.OrderBy(s => s.SortOrder))
        {
            single.SortOrder = ++singleIndex;
            ExecuteNonQuery(conn, tx,
                """
                INSERT INTO single_projects (id, project_id, code, name, sort_order, building_area)
                VALUES ($id, $pid, $code, $name, $sort, $area);
                """,
                ("$id", single.Id.ToString()),
                ("$pid", project.Id.ToString()),
                ("$code", single.Code),
                ("$name", single.Name),
                ("$sort", single.SortOrder),
                ("$area", Dec(single.BuildingArea)));

            var unitIndex = 0;
            foreach (var unit in single.UnitProjects.OrderBy(u => u.SortOrder))
            {
                unit.SortOrder = ++unitIndex;
                ExecuteNonQuery(conn, tx,
                    """
                    INSERT INTO unit_projects (id, single_project_id, code, name, specialty, sort_order, building_area)
                    VALUES ($id, $sid, $code, $name, $spec, $sort, $area);
                    """,
                    ("$id", unit.Id.ToString()),
                    ("$sid", single.Id.ToString()),
                    ("$code", unit.Code),
                    ("$name", unit.Name),
                    ("$spec", unit.Specialty),
                    ("$sort", unit.SortOrder),
                    ("$area", Dec(unit.BuildingArea)));

                var boqIndex = 0;
                foreach (var boq in unit.BoqItems.OrderBy(b => b.SortOrder))
                {
                    boq.SortOrder = ++boqIndex;
                    ExecuteNonQuery(conn, tx,
                        """
                        INSERT INTO boq_items (id, unit_project_id, sort_order, is_section_header, code, name, feature_description, unit, quantity)
                        VALUES ($id, $uid, $sort, $hdr, $code, $name, $feat, $unit, $qty);
                        """,
                        ("$id", boq.Id.ToString()),
                        ("$uid", unit.Id.ToString()),
                        ("$sort", boq.SortOrder),
                        ("$hdr", boq.IsSectionHeader ? 1 : 0),
                        ("$code", boq.Code),
                        ("$name", boq.Name),
                        ("$feat", boq.FeatureDescription),
                        ("$unit", boq.Unit),
                        ("$qty", Dec(boq.Quantity)));

                    var quotaIndex = 0;
                    foreach (var quota in boq.QuotaItems)
                    {
                        quotaIndex++;
                        ExecuteNonQuery(conn, tx,
                            """
                            INSERT INTO quota_items (id, boq_item_id, sort_order, code, name, unit, quantity, adjustment_factor, management_fee_base, management_rate, profit_rate, risk_rate, conversion_note)
                            VALUES ($id, $bid, $sort, $code, $name, $unit, $qty, $adj, $base, $mr, $pr, $rr, $note);
                            """,
                            ("$id", quota.Id.ToString()),
                            ("$bid", boq.Id.ToString()),
                            ("$sort", quotaIndex),
                            ("$code", quota.Code),
                            ("$name", quota.Name),
                            ("$unit", quota.Unit),
                            ("$qty", Dec(quota.Quantity)),
                            ("$adj", Dec(quota.AdjustmentFactor)),
                            ("$base", (int)quota.ManagementFeeBase),
                            ("$mr", Dec(quota.ManagementRate)),
                            ("$pr", Dec(quota.ProfitRate)),
                            ("$rr", Dec(quota.RiskRate)),
                            ("$note", quota.ConversionNote));

                        var resIndex = 0;
                        foreach (var res in quota.Resources)
                        {
                            resIndex++;
                            ExecuteNonQuery(conn, tx,
                                """
                                INSERT INTO quota_resources (id, quota_item_id, sort_order, resource_code, name, spec, category, unit, consumption, base_price, market_price)
                                VALUES ($id, $qid, $sort, $rcode, $name, $spec, $cat, $unit, $cons, $bp, $mp);
                                """,
                                ("$id", res.Id.ToString()),
                                ("$qid", quota.Id.ToString()),
                                ("$sort", resIndex),
                                ("$rcode", res.ResourceCode),
                                ("$name", res.Name),
                                ("$spec", res.Spec),
                                ("$cat", (int)res.Category),
                                ("$unit", res.Unit),
                                ("$cons", Dec(res.Consumption)),
                                ("$bp", Dec(res.BasePrice)),
                                ("$mp", Dec(res.MarketPrice)));
                        }
                    }
                }

                var measureIndex = 0;
                foreach (var m in unit.MeasureItems.OrderBy(x => x.SortOrder))
                {
                    m.SortOrder = ++measureIndex;
                    ExecuteNonQuery(conn, tx,
                        """
                        INSERT INTO measure_items (id, unit_project_id, sort_order, code, name, measure_kind, calc_base_expr, rate, unit, quantity, unit_price, is_non_competitive, remark)
                        VALUES ($id, $uid, $sort, $code, $name, $kind, $expr, $rate, $unit, $qty, $up, $nc, $rem);
                        """,
                        ("$id", m.Id.ToString()),
                        ("$uid", unit.Id.ToString()),
                        ("$sort", m.SortOrder),
                        ("$code", m.Code),
                        ("$name", m.Name),
                        ("$kind", (int)m.MeasureKind),
                        ("$expr", m.CalculationBaseExpression),
                        ("$rate", Dec(m.Rate)),
                        ("$unit", m.Unit),
                        ("$qty", Dec(m.Quantity)),
                        ("$up", Dec(m.UnitPrice)),
                        ("$nc", m.IsNonCompetitive ? 1 : 0),
                        ("$rem", m.Remark));
                }

                var otherIndex = 0;
                foreach (var o in unit.OtherItems.OrderBy(x => x.SortOrder))
                {
                    o.SortOrder = ++otherIndex;
                    ExecuteNonQuery(conn, tx,
                        """
                        INSERT INTO other_items (id, unit_project_id, sort_order, code, name, kind, unit, quantity, unit_price, remark)
                        VALUES ($id, $uid, $sort, $code, $name, $kind, $unit, $qty, $up, $rem);
                        """,
                        ("$id", o.Id.ToString()),
                        ("$uid", unit.Id.ToString()),
                        ("$sort", o.SortOrder),
                        ("$code", o.Code),
                        ("$name", o.Name),
                        ("$kind", (int)o.Kind),
                        ("$unit", o.Unit),
                        ("$qty", Dec(o.Quantity)),
                        ("$up", Dec(o.UnitPrice)),
                        ("$rem", o.Remark));
                }

                var feeIndex = 0;
                foreach (var f in unit.FeeProgramRows.OrderBy(x => x.SortOrder))
                {
                    f.SortOrder = ++feeIndex;
                    ExecuteNonQuery(conn, tx,
                        """
                        INSERT INTO fee_program_rows (id, unit_project_id, sort_order, code, name, formula, rate, is_system_row, remark)
                        VALUES ($id, $uid, $sort, $code, $name, $formula, $rate, $sys, $rem);
                        """,
                        ("$id", f.Id.ToString()),
                        ("$uid", unit.Id.ToString()),
                        ("$sort", f.SortOrder),
                        ("$code", f.Code),
                        ("$name", f.Name),
                        ("$formula", f.Formula),
                        ("$rate", f.Rate.HasValue ? Dec(f.Rate.Value) : DBNull.Value),
                        ("$sys", f.IsSystemRow ? 1 : 0),
                        ("$rem", f.Remark));
                }
            }
        }

        tx.Commit();
    }

    public CostProject Load(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("未找到工程文件", filePath);

        var connString = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();

        using var conn = new SqliteConnection(connString);
        conn.Open();

        var hasStandardVersionCol = HasColumn(conn, "projects", "standard_version");
        var hasExtendedMeta = HasColumn(conn, "projects", "compilation_type");

        CostProject? project = null;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = hasExtendedMeta
                ? "SELECT id, code, name, standard_name, tax_mode, vat_rate, building_area, prepared_by, created_at, updated_at, standard_version, compilation_type, region_name, owner_unit, preparing_unit FROM projects LIMIT 1;"
                : (hasStandardVersionCol
                    ? "SELECT id, code, name, standard_name, tax_mode, vat_rate, building_area, prepared_by, created_at, updated_at, standard_version FROM projects LIMIT 1;"
                    : "SELECT id, code, name, standard_name, tax_mode, vat_rate, building_area, prepared_by, created_at, updated_at FROM projects LIMIT 1;");
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
                throw new InvalidDataException("工程文件不包含有效的项目数据");

            var stdName = reader.GetString(3);
            var stdVer = hasStandardVersionCol || hasExtendedMeta
                ? (PricingStandardVersion)reader.GetInt32(10)
                : (stdName.Contains("2013", StringComparison.Ordinal) ? PricingStandardVersion.Gb2013 : PricingStandardVersion.Gb2024);

            project = new CostProject
            {
                Id = Guid.Parse(reader.GetString(0)),
                Code = reader.GetString(1),
                Name = reader.GetString(2),
                StandardName = stdName,
                StandardVersion = stdVer,
                CompilationType = hasExtendedMeta ? (ProjectCompilationType)reader.GetInt32(11) : ProjectCompilationType.BiddingControlPrice,
                RegionName = hasExtendedMeta ? reader.GetString(12) : "国家标准（通用）",
                OwnerUnit = hasExtendedMeta ? reader.GetString(13) : string.Empty,
                PreparingUnit = hasExtendedMeta ? reader.GetString(14) : string.Empty,
                TaxMode = (TaxMode)reader.GetInt32(4),
                VatRate = ParseDec(reader.GetString(5)),
                BuildingArea = ParseDec(reader.GetString(6)),
                PreparedBy = reader.GetString(7),
                CreatedAt = DateTime.Parse(reader.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                UpdatedAt = DateTime.Parse(reader.GetString(9), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            };
        }

        var singleMap = new Dictionary<Guid, SingleProject>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, code, name, sort_order, building_area FROM single_projects ORDER BY sort_order;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var s = new SingleProject
                {
                    Id = Guid.Parse(reader.GetString(0)),
                    Code = reader.GetString(1),
                    Name = reader.GetString(2),
                    SortOrder = reader.GetInt32(3),
                    BuildingArea = ParseDec(reader.GetString(4))
                };
                project.SingleProjects.Add(s);
                singleMap[s.Id] = s;
            }
        }

        var unitMap = new Dictionary<Guid, UnitProject>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, single_project_id, code, name, specialty, sort_order, building_area FROM unit_projects ORDER BY sort_order;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var sid = Guid.Parse(reader.GetString(1));
                var u = new UnitProject
                {
                    Id = Guid.Parse(reader.GetString(0)),
                    Code = reader.GetString(2),
                    Name = reader.GetString(3),
                    Specialty = reader.GetString(4),
                    SortOrder = reader.GetInt32(5),
                    BuildingArea = ParseDec(reader.GetString(6))
                };
                if (singleMap.TryGetValue(sid, out var single))
                    single.UnitProjects.Add(u);
                unitMap[u.Id] = u;
            }
        }

        var boqMap = new Dictionary<Guid, BoqItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, unit_project_id, sort_order, is_section_header, code, name, feature_description, unit, quantity FROM boq_items ORDER BY sort_order;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var uid = Guid.Parse(reader.GetString(1));
                var b = new BoqItem
                {
                    Id = Guid.Parse(reader.GetString(0)),
                    SortOrder = reader.GetInt32(2),
                    IsSectionHeader = reader.GetInt32(3) == 1,
                    Code = reader.GetString(4),
                    Name = reader.GetString(5),
                    FeatureDescription = reader.GetString(6),
                    Unit = reader.GetString(7),
                    Quantity = ParseDec(reader.GetString(8))
                };
                if (unitMap.TryGetValue(uid, out var unit))
                    unit.BoqItems.Add(b);
                boqMap[b.Id] = b;
            }
        }

        var quotaMap = new Dictionary<Guid, QuotaItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, boq_item_id, code, name, unit, quantity, adjustment_factor, management_fee_base, management_rate, profit_rate, risk_rate, conversion_note FROM quota_items ORDER BY sort_order;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var bid = Guid.Parse(reader.GetString(1));
                var q = new QuotaItem
                {
                    Id = Guid.Parse(reader.GetString(0)),
                    Code = reader.GetString(2),
                    Name = reader.GetString(3),
                    Unit = reader.GetString(4),
                    Quantity = ParseDec(reader.GetString(5)),
                    AdjustmentFactor = ParseDec(reader.GetString(6)),
                    ManagementFeeBase = (ManagementFeeBase)reader.GetInt32(7),
                    ManagementRate = ParseDec(reader.GetString(8)),
                    ProfitRate = ParseDec(reader.GetString(9)),
                    RiskRate = ParseDec(reader.GetString(10)),
                    ConversionNote = reader.GetString(11)
                };
                if (boqMap.TryGetValue(bid, out var boq))
                    boq.QuotaItems.Add(q);
                quotaMap[q.Id] = q;
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, quota_item_id, resource_code, name, spec, category, unit, consumption, base_price, market_price FROM quota_resources ORDER BY sort_order;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var qid = Guid.Parse(reader.GetString(1));
                var r = new QuotaResourceLine
                {
                    Id = Guid.Parse(reader.GetString(0)),
                    ResourceCode = reader.GetString(2),
                    Name = reader.GetString(3),
                    Spec = reader.GetString(4),
                    Category = (ResourceCategory)reader.GetInt32(5),
                    Unit = reader.GetString(6),
                    Consumption = ParseDec(reader.GetString(7)),
                    BasePrice = ParseDec(reader.GetString(8)),
                    MarketPrice = ParseDec(reader.GetString(9))
                };
                if (quotaMap.TryGetValue(qid, out var quota))
                    quota.Resources.Add(r);
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, unit_project_id, sort_order, code, name, measure_kind, calc_base_expr, rate, unit, quantity, unit_price, is_non_competitive, remark FROM measure_items ORDER BY sort_order;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var uid = Guid.Parse(reader.GetString(1));
                var m = new MeasureItem
                {
                    Id = Guid.Parse(reader.GetString(0)),
                    SortOrder = reader.GetInt32(2),
                    Code = reader.GetString(3),
                    Name = reader.GetString(4),
                    MeasureKind = (MeasureKind)reader.GetInt32(5),
                    CalculationBaseExpression = reader.GetString(6),
                    Rate = ParseDec(reader.GetString(7)),
                    Unit = reader.GetString(8),
                    Quantity = ParseDec(reader.GetString(9)),
                    UnitPrice = ParseDec(reader.GetString(10)),
                    IsNonCompetitive = reader.GetInt32(11) == 1,
                    Remark = reader.GetString(12)
                };
                if (unitMap.TryGetValue(uid, out var unit))
                    unit.MeasureItems.Add(m);
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, unit_project_id, sort_order, code, name, kind, unit, quantity, unit_price, remark FROM other_items ORDER BY sort_order;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var uid = Guid.Parse(reader.GetString(1));
                var o = new OtherItem
                {
                    Id = Guid.Parse(reader.GetString(0)),
                    SortOrder = reader.GetInt32(2),
                    Code = reader.GetString(3),
                    Name = reader.GetString(4),
                    Kind = (OtherItemKind)reader.GetInt32(5),
                    Unit = reader.GetString(6),
                    Quantity = ParseDec(reader.GetString(7)),
                    UnitPrice = ParseDec(reader.GetString(8)),
                    Remark = reader.GetString(9)
                };
                if (unitMap.TryGetValue(uid, out var unit))
                    unit.OtherItems.Add(o);
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, unit_project_id, sort_order, code, name, formula, rate, is_system_row, remark FROM fee_program_rows ORDER BY sort_order;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var uid = Guid.Parse(reader.GetString(1));
                var f = new FeeProgramRow
                {
                    Id = Guid.Parse(reader.GetString(0)),
                    SortOrder = reader.GetInt32(2),
                    Code = reader.GetString(3),
                    Name = reader.GetString(4),
                    Formula = reader.GetString(5),
                    Rate = reader.IsDBNull(6) ? null : ParseDec(reader.GetString(6)),
                    IsSystemRow = reader.GetInt32(7) == 1,
                    Remark = reader.GetString(8)
                };
                if (unitMap.TryGetValue(uid, out var unit))
                    unit.FeeProgramRows.Add(f);
            }
        }

        PricingEngine.RecalculateProject(project);
        return project;
    }

    private static void EnsureSchema(SqliteConnection conn, SqliteTransaction tx)
    {
        const string ddl =
            """
            CREATE TABLE IF NOT EXISTS meta_info (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS projects (
                id TEXT PRIMARY KEY,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                standard_name TEXT NOT NULL,
                standard_version INTEGER NOT NULL DEFAULT 1,
                compilation_type INTEGER NOT NULL DEFAULT 0,
                region_name TEXT NOT NULL DEFAULT '国家标准（通用）',
                owner_unit TEXT NOT NULL DEFAULT '',
                preparing_unit TEXT NOT NULL DEFAULT '',
                tax_mode INTEGER NOT NULL,
                vat_rate TEXT NOT NULL,
                building_area TEXT NOT NULL,
                prepared_by TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS single_projects (
                id TEXT PRIMARY KEY,
                project_id TEXT NOT NULL,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                sort_order INTEGER NOT NULL,
                building_area TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS unit_projects (
                id TEXT PRIMARY KEY,
                single_project_id TEXT NOT NULL,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                specialty TEXT NOT NULL,
                sort_order INTEGER NOT NULL,
                building_area TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS boq_items (
                id TEXT PRIMARY KEY,
                unit_project_id TEXT NOT NULL,
                sort_order INTEGER NOT NULL,
                is_section_header INTEGER NOT NULL,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                feature_description TEXT NOT NULL,
                unit TEXT NOT NULL,
                quantity TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS quota_items (
                id TEXT PRIMARY KEY,
                boq_item_id TEXT NOT NULL,
                sort_order INTEGER NOT NULL,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                unit TEXT NOT NULL,
                quantity TEXT NOT NULL,
                adjustment_factor TEXT NOT NULL,
                management_fee_base INTEGER NOT NULL,
                management_rate TEXT NOT NULL,
                profit_rate TEXT NOT NULL,
                risk_rate TEXT NOT NULL,
                conversion_note TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS quota_resources (
                id TEXT PRIMARY KEY,
                quota_item_id TEXT NOT NULL,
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
            CREATE TABLE IF NOT EXISTS measure_items (
                id TEXT PRIMARY KEY,
                unit_project_id TEXT NOT NULL,
                sort_order INTEGER NOT NULL,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                measure_kind INTEGER NOT NULL,
                calc_base_expr TEXT NOT NULL,
                rate TEXT NOT NULL,
                unit TEXT NOT NULL,
                quantity TEXT NOT NULL,
                unit_price TEXT NOT NULL,
                is_non_competitive INTEGER NOT NULL,
                remark TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS other_items (
                id TEXT PRIMARY KEY,
                unit_project_id TEXT NOT NULL,
                sort_order INTEGER NOT NULL,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                kind INTEGER NOT NULL,
                unit TEXT NOT NULL,
                quantity TEXT NOT NULL,
                unit_price TEXT NOT NULL,
                remark TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS fee_program_rows (
                id TEXT PRIMARY KEY,
                unit_project_id TEXT NOT NULL,
                sort_order INTEGER NOT NULL,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                formula TEXT NOT NULL,
                rate TEXT NULL,
                is_system_row INTEGER NOT NULL,
                remark TEXT NOT NULL
            );
            """;

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = ddl;
        cmd.ExecuteNonQuery();
    }

    private static void ClearExistingData(SqliteConnection conn, SqliteTransaction tx)
    {
        string[] tables =
        [
            "fee_program_rows",
            "other_items",
            "measure_items",
            "quota_resources",
            "quota_items",
            "boq_items",
            "unit_projects",
            "single_projects",
            "projects",
            "meta_info"
        ];
        // Refuse to replace data belonging to another edition of the project format.
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT GLOB 'sqlite_*';";
            using (var reader = check.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (!tables.Contains(reader.GetString(0), StringComparer.OrdinalIgnoreCase))
                        throw new InvalidOperationException("该文件包含其他版本的扩展数据，请另存为新的计价工程。");
                }
            }
            check.CommandText = "SELECT 1 FROM meta_info WHERE key NOT IN ('schema_version', 'app') LIMIT 1;";
            if (check.ExecuteScalar() is not null)
                throw new InvalidOperationException("该文件包含其他版本的扩展信息，请另存为新的计价工程。");
        }
        foreach (var table in tables)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"DELETE FROM {table};";
            cmd.ExecuteNonQuery();
        }
    }

    private static void ExecuteNonQuery(
        SqliteConnection conn,
        SqliteTransaction tx,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, val) in parameters)
            cmd.Parameters.AddWithValue(name, val);
        cmd.ExecuteNonQuery();
    }

    private static bool HasColumn(SqliteConnection conn, string tableName, string columnName)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({tableName});";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string Dec(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static decimal ParseDec(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0m;
}
