import os
import re
import glob
import uuid
import sqlite3
from decimal import Decimal, ROUND_HALF_UP
from typing import Dict, List, Optional, Tuple

import pymupdf

ROOT_DIR = r"D:\CostCraft\data\广东定额"
OUT_DB = r"d:\CostCraft\data\guangdong_2018_quotas.db"

MGMT_BASE_LABOR = 0
MGMT_BASE_LM = 1
MGMT_BASE_FULL_PROFIT = 3

CAT_LABOR = 0
CAT_MATERIAL = 1
CAT_MAIN_MATERIAL = 2
CAT_MACHINE = 3

CODE_PATTERN = re.compile(r"^[A-Z]\d+(?:-\d+)+$")
RES_LINE_CODE_RE = re.compile(r"^(?:(?:人工|材料|主材|机具|机械)\s*)?(\d{6,10})\s*(.*)$")
UNIT_TOKEN_RE = re.compile(
    r"^(?:\d+(?:\.\d+)?)?(?:m[23]?|mm2|km|cm|dm|t|kg|g|m|个|组|套|座|株|丛|根|块|付|副|处|项|台班|台|工日|百米|站|点|系统|面|扇|樘|片|张|条|卷|孔|口|对|层|跨|榀|次|台次|t·km|km|㎡|m²|m³|\ue000|\ue001|\ue002)$",
    re.IGNORECASE,
)

LIBRARY_CONFIGS = [
    ("广东省房屋建筑与装饰工程综合定额(2018)", "广东2018-房屋建筑与装饰工程", MGMT_BASE_LM, 20.00, 15.50),
    ("广东省通用安装工程综合定额(2018)", "广东2018-通用安装工程", MGMT_BASE_LM, 20.00, 27.72),
    ("广东省市政工程综合定额(2018)", "广东2018-市政工程", MGMT_BASE_LM, 15.00, 15.82),
    ("广东省园林绿化工程综合定额(2018)", "广东2018-园林绿化工程", MGMT_BASE_LM, 18.00, 13.00),
    ("广东省城市地下综合管廊工程综合定额(2018)", "广东2018-城市地下综合管廊", MGMT_BASE_LM, 15.00, 15.82),
    ("广东省城市轨道交通工程综合定额(2018)", "广东2018-城市轨道交通", MGMT_BASE_FULL_PROFIT, 7.00, 15.00),
    ("广东省传统建筑保护修复工程综合定额（2018）", "广东2018-传统建筑保护修复", MGMT_BASE_LABOR, 20.00, 20.00),
    ("广东省城乡环境卫生作业综合定额(2019)", "广东2019-城乡环境卫生作业", MGMT_BASE_LM, 5.00, 13.00),
]

TIERS = ["一类", "二类", "三类", "四类"]


def norm_text(s: str) -> str:
    if not s:
        return ""
    s = (
        s.replace("\ue000", "m3")
        .replace("\ue001", "m2")
        .replace("\ue002", "mm2")
        .replace("㎡", "m2")
        .replace("m²", "m2")
        .replace("m³", "m3")
    )
    return re.sub(r"[ \t\r\n]+", " ", s).strip()


def norm_unit(s: str) -> str:
    return norm_text(s).replace(" ", "")


def parse_number(s: str) -> Optional[float]:
    s = norm_text(s).replace(",", "").replace(" ", "")
    if not s or s in {"-", "—", "--", "/"}:
        return None
    try:
        return float(s)
    except ValueError:
        return None


def round_money(val: float, places: int = 2) -> float:
    q = Decimal(str(val)).quantize(Decimal("1." + "0" * places), rounding=ROUND_HALF_UP)
    return float(q)


def infer_specialty(pdf_name: str, folder_name: str, current_chapter: str) -> str:
    if "房屋建筑" in folder_name:
        if current_chapter:
            m = re.match(r"^[A-Z]\.\d+(?:\.\d+)*\s+(.+)$", current_chapter)
            return m.group(1).strip() if m else current_chapter
        return "房屋建筑与装饰工程"
    if "通用安装" in folder_name:
        base = os.path.splitext(pdf_name)[0]
        base = re.sub(r"190\d+", "", base).replace("（上）", "").replace("（下）", "").replace("(上)", "").replace("(下)", "").strip()
        return base
    if "市政工程" in folder_name:
        base = os.path.splitext(pdf_name)[0]
        base = re.sub(r"2019\d+", "", base).replace("第八册", "D.8 ").strip()
        return base
    if "园林绿化" in folder_name:
        if current_chapter:
            m = re.match(r"^[A-Z]\.\d+(?:\.\d+)*\s+(.+)$", current_chapter)
            return m.group(1).strip() if m else current_chapter
        return "园林绿化工程"
    if "管廊" in folder_name:
        return "管廊安装工程" if "安装" in pdf_name else "管廊建筑装饰工程"
    if "轨道交通" in folder_name:
        base = os.path.splitext(pdf_name)[0]
        base = re.sub(r"^\d+-", "", base)
        base = re.sub(r"2018\d+", "", base).strip()
        return base
    if "传统建筑" in folder_name:
        if current_chapter:
            m = re.match(r"^[A-Z]\.\d+(?:\.\d+)*\s+(.+)$", current_chapter)
            return m.group(1).strip() if m else current_chapter
        return "传统建筑保护修复"
    if "环境卫生" in folder_name:
        if current_chapter:
            m = re.match(r"^[A-Z]\.\d+(?:\.\d+)*\s+(.+)$", current_chapter)
            return m.group(1).strip() if m else current_chapter
        return "城乡环境卫生作业"
    return current_chapter or folder_name


def extract_lines(page: pymupdf.Page) -> List[Tuple[float, float, float, float, str]]:
    h = page.rect.height
    d = page.get_text("dict")
    lines = []
    for b in d.get("blocks", []):
        if b.get("type") != 0:
            continue
        for ln in b.get("lines", []):
            txt = "".join(s.get("text", "") for s in ln.get("spans", []))
            txt = norm_text(txt)
            if not txt:
                continue
            x0, y0, x1, y1 = ln["bbox"]
            if y0 > h - 38 and len(txt) <= 6 and txt.isdigit():
                continue
            lines.append((x0, y0, x1, y1, txt))
    lines.sort(key=lambda r: (round(r[1], 1), r[0]))
    return lines


def join_y_band_text(lines: List[Tuple[float, float, float, float, str]]) -> str:
    return "".join(r[4] for r in sorted(lines, key=lambda r: r[0]))


def find_header_rows(lines_in_block: List[Tuple[float, float, float, float, str]], y_min: float, y_max: float) -> List[List[Tuple[float, float, float, float, str]]]:
    sel = [ln for ln in lines_in_block if y_min <= ln[1] <= y_max]
    sel.sort(key=lambda r: (r[1], r[0]))
    rows: List[List[Tuple[float, float, float, float, str]]] = []
    for ln in sel:
        if not rows or abs(ln[1] - rows[-1][0][1]) > 4.0:
            rows.append([ln])
        else:
            rows[-1].append(ln)
    return rows


def overlap_len(a0: float, a1: float, b0: float, b1: float) -> float:
    return max(0.0, min(a1, b1) - max(a0, b0))


def build_col_bounds(code_spans: List[Tuple[float, float, float, float, str]], page_w: float) -> List[Tuple[float, float]]:
    centers = [(s[0] + s[2]) / 2.0 for s in code_spans]
    bounds = []
    left_limit = max(290.0, centers[0] - 45.0) if centers else 290.0
    right_limit = min(page_w - 20.0, centers[-1] + 55.0) if centers else page_w - 20.0
    for i, cx in enumerate(centers):
        x0 = left_limit if i == 0 else (centers[i - 1] + cx) / 2.0
        x1 = right_limit if i == len(centers) - 1 else (cx + centers[i + 1]) / 2.0
        bounds.append((x0, x1))
    return bounds


def match_col_index(x0: float, x1: float, bounds: List[Tuple[float, float]]) -> int:
    cx = (x0 + x1) / 2.0
    for i, (bx0, bx1) in enumerate(bounds):
        if bx0 <= cx <= bx1:
            return i
    best_i = 0
    best_d = 1e9
    for i, (bx0, bx1) in enumerate(bounds):
        bcx = (bx0 + bx1) / 2.0
        if abs(cx - bcx) < best_d:
            best_d = abs(cx - bcx)
            best_i = i
    return best_i


def classify_resource(code: str, name: str, unit: str, raw_qty: str) -> Optional[int]:
    s_qty = raw_qty.strip()
    if s_qty.startswith("(") and s_qty.endswith(")"):
        return None
    if s_qty.startswith("[") and s_qty.endswith("]"):
        return CAT_MAIN_MATERIAL

    u = norm_unit(unit)
    if code.startswith("0001001") or (name.startswith("人工费") and u == "元"):
        return CAT_LABOR
    if "机具费" in name or u == "台班" or code.startswith(("990", "991", "992")):
        if code.startswith("9945"):
            return CAT_MATERIAL
        return CAT_MACHINE
    return CAT_MATERIAL


def parse_consumption(raw_qty: str) -> Optional[float]:
    s = norm_text(raw_qty).strip()
    if not s or s in {"-", "—", "--", "/"}:
        return None
    if s.startswith("(") and s.endswith(")"):
        return None
    if s.startswith("[") and s.endswith("]"):
        s = s[1:-1].strip()
    return parse_number(s)


def extract_resources_from_region(
    res_spans: List[Tuple[float, float, float, float, str]],
    bounds: List[Tuple[float, float]],
    ncols: int,
) -> List[List[dict]]:
    anchors = []
    for ln in res_spans:
        if 40.0 <= ln[0] <= 215.0:
            m_rc = RES_LINE_CODE_RE.match(ln[4].strip())
            if m_rc:
                anchors.append((ln[1], m_rc.group(1), m_rc.group(2).strip(), ln[0]))
    anchors.sort(key=lambda a: a[0])

    col_resources: List[List[dict]] = [[] for _ in range(ncols)]

    for ai, (ay, rcode, rname_head, ax0) in enumerate(anchors):
        y_slot_start = ay - 4.0
        y_slot_end = (anchors[ai + 1][0] - 4.0) if ai + 1 < len(anchors) else 1e9

        slot_lines = [ln for ln in res_spans if y_slot_start <= ln[1] < y_slot_end]

        name_extra_parts = []
        runit = ""
        rprice: Optional[float] = None
        col_raw_qty: List[str] = [""] * ncols

        for sx0, sy0, sx1, sy1, stxt in slot_lines:
            if abs(sy0 - ay) <= 2.5 and abs(sx0 - ax0) <= 2.5:
                continue
            if 68.0 <= sx0 <= 215.0 and sy0 > ay + 1.5:
                name_extra_parts.append(stxt.strip())
            elif 208.0 <= sx0 < 245.0:
                runit = norm_unit(stxt)
            elif 244.0 <= sx0 < 288.0:
                p_val = parse_number(stxt)
                if p_val is not None:
                    rprice = p_val
            elif sx0 >= 285.0:
                ci = match_col_index(sx0, sx1, bounds)
                col_raw_qty[ci] = stxt.strip()

        rname = norm_text(rname_head)
        rspec = norm_text(" ".join(p for p in name_extra_parts if p).strip())
        if not rname and rspec:
            rname = rspec
            rspec = ""

        if not runit:
            runit = "元" if rcode.startswith("0001001") else "项"

        for ci in range(ncols):
            raw_q = col_raw_qty[ci]
            if not raw_q or raw_q in {"-", "—", "--"}:
                continue
            cat = classify_resource(rcode, rname, runit, raw_q)
            if cat is None:
                continue

            qty = parse_consumption(raw_q)
            if qty is None or qty <= 0.0:
                continue

            if cat == CAT_LABOR:
                bp = 1.00
                mp = 1.00
                unit_final = "元"
                cons_final = qty
            elif cat == CAT_MAIN_MATERIAL:
                bp = 0.0
                mp = 0.0
                unit_final = runit
                cons_final = qty
            else:
                price_val = rprice if rprice is not None else 0.0
                bp = price_val
                mp = price_val
                unit_final = runit
                cons_final = qty

            col_resources[ci].append({
                "resource_code": rcode,
                "name": rname,
                "spec": rspec,
                "category": cat,
                "unit": unit_final,
                "consumption": cons_final,
                "base_price": bp,
                "market_price": mp,
            })

    return col_resources


def parse_table_block(
    block_lines: List[Tuple[float, float, float, float, str]],
    page_w: float,
    folder_name: str,
    pdf_name: str,
    chapter_name: str,
    lib_cfg: Tuple[str, str, int, float, float],
    recent_entries_by_code: Dict[str, List[dict]],
) -> List[dict]:
    _, lib_name, mgmt_base, profit_rate, fallback_mgmt_rate = lib_cfg

    y_code = None
    y_base = None
    y_labor = None
    y_mat = None
    y_mach = None
    y_mgmt = None
    y_colhdr = None
    is_continuation = any("续上表" in ln[4] for ln in block_lines)

    for x0, y0, x1, y1, txt in block_lines:
        compact = txt.replace(" ", "")
        if y_code is None and compact == "定额编号" and x0 < 230:
            y_code = y0
        elif y_code is not None:
            if y_base is None and compact in {"基价(元)", "基价（元）"} and x0 < 230:
                y_base = y0
            elif y_labor is None and compact in {"人工费(元)", "人工费（元）"} and x0 < 240:
                y_labor = y0
            elif y_mat is None and compact in {"材料费(元)", "材料费（元）"} and x0 < 240:
                y_mat = y0
            elif y_mach is None and compact in {"机具费(元)", "机具费（元）", "机械费(元)", "机械费（元）", "作业机具费(元)"} and x0 < 240:
                y_mach = y0
            elif y_mgmt is None and compact in {"管理费(元)", "管理费（元）"} and x0 < 240:
                y_mgmt = y0
            elif y_colhdr is None and compact == "分类" and x0 < 90:
                y_colhdr = y0
                break

    if y_code is None:
        return []

    code_spans = [
        ln for ln in block_lines
        if abs(ln[1] - y_code) <= 5.0 and ln[0] > 270 and CODE_PATTERN.match(ln[4].strip())
    ]
    code_spans.sort(key=lambda r: r[0])
    if not code_spans:
        return []

    bounds = build_col_bounds(code_spans, page_w)
    ncols = len(code_spans)

    # Handle 续上表 (continuation page without 基价(元))
    if y_base is None or (is_continuation and y_colhdr is None):
        first_res_y = None
        for ln in block_lines:
            if ln[1] > y_code + 10.0 and 40.0 <= ln[0] <= 215.0 and RES_LINE_CODE_RE.match(ln[4].strip()):
                first_res_y = ln[1]
                break
        if first_res_y is None:
            return []
        res_spans = [ln for ln in block_lines if ln[1] >= first_res_y - 4.0]
        cont_resources = extract_resources_from_region(res_spans, bounds, ncols)
        for ci, sp in enumerate(code_spans):
            qcode = sp[4].strip()
            existing_list = recent_entries_by_code.get(qcode)
            if existing_list and cont_resources[ci]:
                for target in existing_list:
                    # Only append non-labor lines if tiered
                    extra = [r for r in cont_resources[ci] if not target.get("_tier") or r["category"] != CAT_LABOR]
                    target["resources"].extend(extra)
        return []

    if y_colhdr is None:
        y_colhdr = (y_mgmt or y_mach or y_mat or y_labor or y_base) + 12.0

    # Extract unit hint right above y_code
    unit_hint = ""
    unit_lines_above = [ln for ln in block_lines if (y_code - 26.0) <= ln[1] < (y_code - 3.0) and "计量单位" in ln[4]]
    if unit_lines_above:
        uy = unit_lines_above[-1][1]
        same_y = [ln for ln in block_lines if abs(ln[1] - uy) <= 3.5 and ln[0] >= 400]
        joined = join_y_band_text(same_y)
        m_u = re.search(r"计量单位[：:]\s*(.+)$", joined)
        if m_u:
            unit_hint = norm_unit(m_u.group(1))
    table_unit_mode = (not unit_hint) or ("见表" in unit_hint)

    # Check if there are regional tier rows (一类 / 二类 / 三类 / 四类) as in 环卫(2019)
    tier_spans = [ln for ln in block_lines if y_base - 25.0 <= ln[1] <= y_colhdr and 230.0 <= ln[0] <= 275.0 and ln[4].strip() in TIERS]
    has_tiers = len(tier_spans) >= 4

    # Header end y_hdr_end: above first value row (might be slightly above y_base if tiered)
    y_hdr_end = (y_base - 22.0) if has_tiers else (y_base - 4.0)
    name_rows = find_header_rows(block_lines, y_code + 5.0, y_hdr_end)
    col_name_parts: List[List[str]] = [[] for _ in range(ncols)]
    col_units: List[str] = [unit_hint if not table_unit_mode else "" for _ in range(ncols)]

    for r_idx, row_spans in enumerate(name_rows):
        value_spans = [sp for sp in row_spans if sp[0] > 280]
        is_last_row = (r_idx == len(name_rows) - 1)
        for sx0, sy0, sx1, sy1, stxt in value_spans:
            stxt_clean = stxt.strip()
            if not stxt_clean or stxt_clean == "-":
                continue
            u_cand = norm_unit(stxt_clean)
            if table_unit_mode and is_last_row and UNIT_TOKEN_RE.match(u_cand):
                matched_any = False
                for ci, (bx0, bx1) in enumerate(bounds):
                    if overlap_len(sx0, sx1, bx0, bx1) > 3.0 or (bx0 <= (sx0 + sx1) / 2.0 <= bx1):
                        col_units[ci] = u_cand
                        matched_any = True
                if matched_any:
                    continue

            if len(value_spans) == 1 and not is_last_row and ncols > 1:
                overlaps = list(range(ncols))
            else:
                overlaps = []
                for ci, (bx0, bx1) in enumerate(bounds):
                    if overlap_len(sx0, sx1, bx0, bx1) >= 4.0:
                        overlaps.append(ci)
                if not overlaps:
                    overlaps = [match_col_index(sx0, sx1, bounds)]
            for ci in overlaps:
                col_name_parts[ci].append(stxt_clean)

    for ci in range(ncols):
        if not col_units[ci]:
            prev_valid = next((u for u in col_units if u), "")
            col_units[ci] = prev_valid or "项"

    def extract_row_values(y_target: Optional[float]) -> List[float]:
        vals = [0.0] * ncols
        if y_target is None:
            return vals
        for ln in block_lines:
            if abs(ln[1] - y_target) <= 5.8 and ln[0] >= 285:
                ci = match_col_index(ln[0], ln[2], bounds)
                num = parse_number(ln[4])
                if num is not None:
                    vals[ci] = num
        return vals

    res_spans = [ln for ln in block_lines if ln[1] > y_colhdr + 10.0]
    col_resources = extract_resources_from_region(res_spans, bounds, ncols)
    specialty = infer_specialty(pdf_name, folder_name, chapter_name)
    entries = []

    if has_tiers:
        # Map each tier (一类..四类) inside [y_base-25..y_labor-10] -> base y, inside [y_labor-25..y_mat] -> labor y, inside [y_mgmt-25..y_colhdr] -> mgmt y
        tier_rows_base = {t: ln[1] for ln in tier_spans for t in TIERS if ln[4].strip() == t and ln[1] < (y_labor or 1e9) - 22.0}
        tier_rows_labor = {t: ln[1] for ln in tier_spans for t in TIERS if ln[4].strip() == t and (y_labor or 0) - 25.0 <= ln[1] < (y_mat or 1e9) - 5.0}
        tier_rows_mgmt = {t: ln[1] for ln in tier_spans for t in TIERS if ln[4].strip() == t and ln[1] >= (y_mgmt or 0) - 25.0}

        for ci in range(ncols):
            base_code = code_spans[ci][4].strip()
            base_name = re.sub(r"\s+", " ", " ".join(col_name_parts[ci])).strip() or chapter_name or base_code
            qunit = col_units[ci]
            all_res = col_resources[ci]
            labor_res = [r for r in all_res if r["category"] == CAT_LABOR]
            other_res = [r for r in all_res if r["category"] != CAT_LABOR]

            for ti_idx, tier_name in enumerate(TIERS):
                pb = extract_row_values(tier_rows_base.get(tier_name))[ci]
                pl = extract_row_values(tier_rows_labor.get(tier_name))[ci]
                pm = extract_row_values(y_mat)[ci]
                pmach = extract_row_values(y_mach)[ci]
                pmgmt = extract_row_values(tier_rows_mgmt.get(tier_name))[ci]

                tier_labor = [r for r in labor_res if tier_name in r["name"]]
                if not tier_labor and ti_idx < len(labor_res):
                    tier_labor = [labor_res[ti_idx]]
                if not tier_labor and pl > 0:
                    tier_labor = [{
                        "resource_code": f"0001001{ti_idx+1}",
                        "name": f"人工费 {tier_name}",
                        "spec": "",
                        "category": CAT_LABOR,
                        "unit": "元",
                        "consumption": pl,
                        "base_price": 1.00,
                        "market_price": 1.00,
                    }]

                qcode = base_code if ti_idx == 0 else f"{base_code}-{tier_name}"
                entry = {
                    "id": str(uuid.uuid4()),
                    "library_name": lib_name,
                    "specialty": specialty,
                    "code": qcode,
                    "name": f"{base_name} ({tier_name}地区)",
                    "unit": qunit,
                    "management_fee_base": mgmt_base,
                    "profit_rate": profit_rate,
                    "fallback_mgmt_rate": fallback_mgmt_rate,
                    "pdf_base": pb,
                    "pdf_labor": pl,
                    "pdf_mat": pm,
                    "pdf_mach": pmach,
                    "pdf_mgmt": pmgmt,
                    "resources": [dict(r) for r in tier_labor] + [dict(r) for r in other_res],
                    "_tier": tier_name,
                }
                entries.append(entry)
                recent_entries_by_code.setdefault(base_code, []).append(entry)
        return entries

    pdf_base = extract_row_values(y_base)
    pdf_labor = extract_row_values(y_labor)
    pdf_mat = extract_row_values(y_mat)
    pdf_mach = extract_row_values(y_mach)
    pdf_mgmt = extract_row_values(y_mgmt)

    for ci in range(ncols):
        qcode = code_spans[ci][4].strip()
        qname = re.sub(r"\s+", " ", " ".join(col_name_parts[ci])).strip() or chapter_name or qcode
        qunit = col_units[ci]
        res_list = col_resources[ci]

        if pdf_labor[ci] > 0 and not any(r["category"] == CAT_LABOR for r in res_list):
            res_list.insert(0, {
                "resource_code": "00010010",
                "name": "人工费",
                "spec": "",
                "category": CAT_LABOR,
                "unit": "元",
                "consumption": pdf_labor[ci],
                "base_price": 1.00,
                "market_price": 1.00,
            })

        entry = {
            "id": str(uuid.uuid4()),
            "library_name": lib_name,
            "specialty": specialty,
            "code": qcode,
            "name": qname,
            "unit": qunit,
            "management_fee_base": mgmt_base,
            "profit_rate": profit_rate,
            "fallback_mgmt_rate": fallback_mgmt_rate,
            "pdf_base": pdf_base[ci],
            "pdf_labor": pdf_labor[ci],
            "pdf_mat": pdf_mat[ci],
            "pdf_mach": pdf_mach[ci],
            "pdf_mgmt": pdf_mgmt[ci],
            "resources": res_list,
        }
        entries.append(entry)
        recent_entries_by_code[qcode] = [entry]

    return entries


def finalize_and_verify(entries: List[dict]) -> dict:
    stats = {"parsed": 0, "exact": 0, "mismatches": []}
    for e in entries:
        res_list = e["resources"]
        mgmt_base = e["management_fee_base"]
        calc_labor = round_money(sum(r["consumption"] * r["market_price"] for r in res_list if r["category"] == CAT_LABOR))
        calc_mat = round_money(sum(r["consumption"] * r["market_price"] for r in res_list if r["category"] in (CAT_MATERIAL, CAT_MAIN_MATERIAL)))
        calc_mach = round_money(sum(r["consumption"] * r["market_price"] for r in res_list if r["category"] == CAT_MACHINE))

        fee_base_amt = calc_labor if mgmt_base == MGMT_BASE_LABOR else (calc_labor + calc_mach)
        pdf_mgmt = e["pdf_mgmt"]
        if fee_base_amt > 0 and pdf_mgmt > 0:
            mgmt_rate = round(pdf_mgmt / fee_base_amt * 100.0, 2)
        elif pdf_mgmt == 0:
            mgmt_rate = 0.0
        else:
            mgmt_rate = e["fallback_mgmt_rate"]

        e["default_mgmt_rate"] = mgmt_rate
        e["default_profit_rate"] = e["profit_rate"]
        e["default_risk_rate"] = 0.0

        calc_mgmt = round_money(fee_base_amt * mgmt_rate / 100.0)
        calc_base = round_money(calc_labor + calc_mat + calc_mach + calc_mgmt)

        stats["parsed"] += 1
        diff = abs(calc_base - e["pdf_base"])
        if diff <= 0.15 or (e["pdf_base"] > 0 and diff / e["pdf_base"] <= 0.002):
            stats["exact"] += 1
        else:
            if len(stats["mismatches"]) < 5:
                stats["mismatches"].append((e["code"], e["pdf_base"], calc_base, e["pdf_labor"], calc_labor, e["pdf_mat"], calc_mat, e["pdf_mach"], calc_mach, e["pdf_mgmt"], calc_mgmt))
    return stats


def parse_pdf_file(pdf_path: str, folder_name: str, lib_cfg: Tuple[str, str, int, float, float]) -> Tuple[List[dict], dict]:
    doc = pymupdf.open(pdf_path)
    pdf_name = os.path.basename(pdf_path)
    all_entries: List[dict] = []
    recent_entries_by_code: Dict[str, List[dict]] = {}
    current_chapter = ""
    chapter_re = re.compile(r"^([ACDEGMWH]\.\d+(?:\.\d+)?)\s+(.+)$")

    for pno in range(len(doc)):
        page = doc[pno]
        lines = extract_lines(page)
        if not lines:
            continue

        for x0, y0, x1, y1, txt in lines:
            if y0 > 135:
                break
            m_ch = chapter_re.match(txt)
            if m_ch and "····" not in txt and "..." not in txt:
                current_chapter = txt
                break

        code_anchor_ys = [
            ln[1] for ln in lines
            if ln[4].replace(" ", "") == "定额编号" and ln[0] < 230
        ]
        if not code_anchor_ys:
            continue

        for bi, y_anchor in enumerate(code_anchor_ys):
            y_start = (code_anchor_ys[bi - 1] + 50.0) if bi > 0 else 0.0
            y_block_top = max(y_start, y_anchor - 35.0)
            y_block_bot = (code_anchor_ys[bi + 1] - 35.0) if bi + 1 < len(code_anchor_ys) else page.rect.height

            block_lines = [ln for ln in lines if y_block_top <= ln[1] < y_block_bot]
            entries = parse_table_block(
                block_lines,
                page.rect.width,
                folder_name,
                pdf_name,
                current_chapter,
                lib_cfg,
                recent_entries_by_code,
            )
            all_entries.extend(entries)

    stats = finalize_and_verify(all_entries)
    return all_entries, stats


def write_database(all_entries: List[dict], out_path: str) -> None:
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    tmp_path = out_path + ".tmp"
    if os.path.exists(tmp_path):
        os.remove(tmp_path)

    conn = sqlite3.connect(tmp_path)
    cur = conn.cursor()
    cur.execute("PRAGMA journal_mode=OFF;")
    cur.execute("PRAGMA synchronous=OFF;")

    cur.executescript(
        """
        CREATE TABLE catalog_quotas (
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
        CREATE TABLE catalog_resources (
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
        """
    )

    seen_keys = set()
    quota_rows = []
    resource_rows = []

    for e in all_entries:
        key = (e["library_name"], e["code"])
        if key in seen_keys:
            continue
        seen_keys.add(key)

        qid = e["id"]
        quota_rows.append((
            qid,
            e["library_name"],
            e["specialty"],
            e["code"],
            e["name"],
            e["unit"],
            e["management_fee_base"],
            f"{e['default_mgmt_rate']:.2f}",
            f"{e['default_profit_rate']:.2f}",
            f"{e['default_risk_rate']:.2f}",
        ))

        for sidx, r in enumerate(e["resources"], start=1):
            resource_rows.append((
                qid,
                sidx,
                r["resource_code"],
                r["name"],
                r["spec"],
                r["category"],
                r["unit"],
                f"{r['consumption']:.4f}".rstrip("0").rstrip(".") or "0",
                f"{r['base_price']:.2f}",
                f"{r['market_price']:.2f}",
            ))

    cur.executemany(
        "INSERT INTO catalog_quotas (id, library_name, specialty, code, name, unit, management_fee_base, default_mgmt_rate, default_profit_rate, default_risk_rate) VALUES (?,?,?,?,?,?,?,?,?,?);",
        quota_rows,
    )
    cur.executemany(
        "INSERT INTO catalog_resources (catalog_quota_id, sort_order, resource_code, name, spec, category, unit, consumption, base_price, market_price) VALUES (?,?,?,?,?,?,?,?,?,?);",
        resource_rows,
    )

    cur.executescript(
        """
        CREATE INDEX idx_cq_lib_spec_code ON catalog_quotas(library_name, specialty, code);
        CREATE INDEX idx_cq_code ON catalog_quotas(code);
        CREATE INDEX idx_cq_name ON catalog_quotas(name);
        CREATE INDEX idx_cr_qid ON catalog_resources(catalog_quota_id, sort_order);
        """
    )
    conn.commit()
    conn.close()

    if os.path.exists(out_path):
        os.remove(out_path)
    os.replace(tmp_path, out_path)
    print(f"Saved DB: {out_path} ({os.path.getsize(out_path) / (1024*1024):.2f} MB), unique_quotas={len(quota_rows)}, resources={len(resource_rows)}")


def main():
    grand_entries: List[dict] = []
    total_parsed = 0
    total_exact = 0

    for cfg in LIBRARY_CONFIGS:
        folder_name, lib_name, _, _, _ = cfg
        folder_path = os.path.join(ROOT_DIR, folder_name)
        pdfs = sorted(glob.glob(os.path.join(folder_path, "*.[pP][dD][fF]")))
        lib_entries: List[dict] = []
        lib_parsed = 0
        lib_exact = 0
        lib_mismatches = []

        for pdf_path in pdfs:
            entries, st = parse_pdf_file(pdf_path, folder_name, cfg)
            lib_entries.extend(entries)
            lib_parsed += st["parsed"]
            lib_exact += st["exact"]
            if len(lib_mismatches) < 5:
                lib_mismatches.extend(st["mismatches"][:5 - len(lib_mismatches)])

        grand_entries.extend(lib_entries)
        total_parsed += lib_parsed
        total_exact += lib_exact
        pct = (lib_exact / lib_parsed * 100.0) if lib_parsed else 0.0
        print(f"[{lib_name}] pdfs={len(pdfs)} quotas={lib_parsed} exact={lib_exact} ({pct:.2f}%)", flush=True)
        for m in lib_mismatches[:3]:
            print(f"   mismatch {m[0]}: pdf_base={m[1]} calc={m[2]} | L:{m[3]}/{m[4]} M:{m[5]}/{m[6]} Mac:{m[7]}/{m[8]} Mgmt:{m[9]}/{m[10]}", flush=True)

    overall_pct = (total_exact / total_parsed * 100.0) if total_parsed else 0.0
    print(f"OVERALL: total_quotas={total_parsed}, exact_match={total_exact} ({overall_pct:.2f}%)", flush=True)
    write_database(grand_entries, OUT_DB)


if __name__ == "__main__":
    main()
