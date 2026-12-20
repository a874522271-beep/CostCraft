import os
import re
import sqlite3
import sys
from typing import Dict, List, Optional, Tuple

import numpy as np
import pymupdf
from rapidocr_onnxruntime import RapidOCR

PDF_2013 = r"D:\CostCraft\data\standards\GB50500-2013.pdf"
PDF_2024 = r"D:\CostCraft\data\standards\GB50854-2024.pdf"
OUT_DB = r"d:\CostCraft\data\boq_standards.db"

CODE_RE_2013 = re.compile(r"^(01|03|04)\d{7}$")
CODE_RE_2024 = re.compile(r"^01\d{7}$")
APPENDIX_RE = re.compile(r"附录\s*([A-Z])\s*([^\n\r]+)")
SECTION_RE = re.compile(r"(?:续\s*)?表\s*([A-Z]\.\d+(?:\.\d+)?)\s*([^\n\r（(]*)")

WATERMARK_WORDS = [
    "住房城乡建设部信息公开",
    "住房城乡建设部",
    "信息公开",
    "浏览专用",
    "城乡建设",
]


def clean_multiline(text: Optional[str]) -> str:
    if not text:
        return ""
    s = str(text).replace("\r\n", "\n").replace("\r", "\n")
    s = re.sub(r"(\d+)\s+([^\n]+)\n\s*[.．]\s*", r"\1.\2\n", s)
    s = re.sub(r"(\d+)\s*[.．]\s*", r"\1.", s)
    lines = [ln.strip() for ln in s.split("\n") if ln.strip() and ln.strip() not in {".", "．"}]
    merged: List[str] = []
    for ln in lines:
        if re.match(r"^\d+\.", ln) or not merged:
            merged.append(ln)
        else:
            if re.match(r"^[（(]?\d+[）).、]", ln):
                merged.append(ln)
            else:
                merged[-1] = merged[-1] + ln
    return "\n".join(merged).strip()


def normalize_unit(raw: str, calc_rule: str = "", item_name: str = "") -> str:
    s = re.sub(r"\s+", "", raw or "")
    s = s.replace("㎡", "m2").replace("m²", "m2").replace("m³", "m3")
    s = re.sub(r"m(\d)", r"m\1", s)
    if s == "m":
        hint = (calc_rule or "") + " " + (item_name or "")
        if "体积" in hint or "立方米" in hint:
            return "m3"
        if "面积" in hint or "平方米" in hint:
            return "m2"
    if not s:
        hint = (calc_rule or "") + " " + (item_name or "")
        if "体积" in hint or "立方米" in hint:
            return "m3"
        if "面积" in hint or "平方米" in hint:
            return "m2"
        if "质量" in hint or "重量" in hint or "吨" in hint:
            return "t"
        if "长度" in hint or "延长米" in hint:
            return "m"
        if "数量" in hint:
            return "个"
    return s


def clean_watermark(text: str) -> str:
    s = text.strip()
    for w in WATERMARK_WORDS:
        s = s.replace(w, "")
    return s.strip()


def extract_2013(doc: pymupdf.Document) -> List[Tuple]:
    print("Extracting 13清单 (GB50500-2013)...", flush=True)
    records: Dict[str, Tuple] = {}

    cur_appendix = "A"
    cur_chapter = "附录A 土石方工程"
    cur_section = "表A.1"
    last_unit = ""
    last_rule = ""
    last_work = ""
    last_prefix4 = ""

    def specialty_for_code(code: str, page_idx: int) -> str:
        p = code[:2]
        if p == "01":
            return "房屋建筑与装饰工程"
        if p == "03":
            return "通用安装工程"
        if p == "04":
            return "市政工程"
        if page_idx < 170:
            return "房屋建筑与装饰工程"
        if page_idx < 330:
            return "通用安装工程"
        return "市政工程"

    for pno in range(60, len(doc)):
        page = doc[pno]
        txt = page.get_text()

        m_app = APPENDIX_RE.search(txt)
        if m_app:
            app_letter = m_app.group(1).strip()
            app_title = re.sub(r"\s+", "", m_app.group(2).strip())
            if app_title and "用词" not in app_title and "条文" not in app_title:
                cur_appendix = app_letter
                cur_chapter = f"附录{app_letter} {app_title[:30]}"

        m_sec = SECTION_RE.search(txt)
        if m_sec:
            sec_id = m_sec.group(1).strip()
            sec_title = re.sub(r"\s+", "", m_sec.group(2).strip())
            cur_section = f"表{sec_id} {sec_title[:25]}" if sec_title else f"表{sec_id}"

        tabs = page.find_tables()
        for t in tabs.tables:
            rows = t.extract()
            if not rows or len(rows[0]) < 3:
                continue

            header_text = "".join(str(c or "") for c in rows[0])
            col_count = len(rows[0])
            if "编码" not in header_text and col_count < 4:
                continue

            code_idx = 0
            name_idx = 1
            feat_idx = 2 if col_count >= 5 else -1
            unit_idx = 3 if col_count >= 5 else 2
            rule_idx = 4 if col_count >= 5 else -1
            work_idx = 5 if col_count >= 6 else (col_count - 1 if col_count == 4 else -1)

            if "项目编码" in header_text:
                for idx, cell in enumerate(rows[0]):
                    ct = re.sub(r"\s+", "", str(cell or ""))
                    if "编码" in ct:
                        code_idx = idx
                    elif "名称" in ct:
                        name_idx = idx
                    elif "特征" in ct:
                        feat_idx = idx
                    elif "单位" in ct:
                        unit_idx = idx
                    elif "规则" in ct:
                        rule_idx = idx
                    elif "工作内容" in ct:
                        work_idx = idx

            for row in rows:
                if code_idx >= len(row):
                    continue
                raw_code = re.sub(r"\s+", "", str(row[code_idx] or ""))
                if not CODE_RE_2013.match(raw_code):
                    continue

                if raw_code[:4] != last_prefix4:
                    last_unit = ""
                    last_rule = ""
                    last_work = ""
                    last_prefix4 = raw_code[:4]

                raw_name = re.sub(r"\s+", "", str(row[name_idx] or "")) if name_idx < len(row) else ""
                raw_feat = clean_multiline(row[feat_idx]) if 0 <= feat_idx < len(row) else ""
                raw_unit = str(row[unit_idx] or "") if 0 <= unit_idx < len(row) else ""
                raw_rule = clean_multiline(row[rule_idx]) if 0 <= rule_idx < len(row) else ""
                raw_work = clean_multiline(row[work_idx]) if 0 <= work_idx < len(row) else ""

                if raw_unit.strip():
                    last_unit = raw_unit
                else:
                    raw_unit = last_unit

                if raw_rule.strip():
                    last_rule = raw_rule
                else:
                    raw_rule = last_rule

                if raw_work.strip():
                    last_work = raw_work
                else:
                    raw_work = last_work

                unit = normalize_unit(raw_unit, raw_rule, raw_name)
                spec = specialty_for_code(raw_code, pno)

                if raw_code not in records:
                    records[raw_code] = (
                        "13清单",
                        spec,
                        cur_appendix,
                        cur_chapter,
                        cur_section,
                        raw_code,
                        raw_name,
                        raw_feat,
                        unit,
                        raw_rule,
                        raw_work,
                    )

        if (pno + 1) % 100 == 0:
            print(f"  13清单 progress: page {pno+1}/{len(doc)}, items={len(records)}", flush=True)

    print(f"13清单 extracted total: {len(records)} items", flush=True)
    return list(records.values())


def cluster_1d(indices: np.ndarray, max_gap: int = 3) -> List[int]:
    if len(indices) == 0:
        return []
    groups = [[int(indices[0])]]
    for x in indices[1:]:
        xi = int(x)
        if xi - groups[-1][-1] <= max_gap:
            groups[-1].append(xi)
        else:
            groups.append([xi])
    return [int(round(sum(g) / len(g))) for g in groups]


def normalize_ocr_code(text: str) -> Optional[str]:
    s = re.sub(r"\s+", "", text)
    s = (
        s.replace("O", "0")
        .replace("o", "0")
        .replace("I", "1")
        .replace("l", "1")
        .replace("]", "1")
        .replace("S", "5")
    )
    m = re.search(r"01\d{7}", s)
    return m.group(0) if m else None


def extract_2024(doc: pymupdf.Document) -> List[Tuple]:
    print("Extracting 24清单 (GB/T50854-2024) via RapidOCR...", flush=True)
    ocr = RapidOCR()
    records: Dict[str, Tuple] = {}

    cur_appendix = "A"
    cur_chapter = "附录A 土石方工程"
    cur_section = "表A.1.1"
    last_unit = ""
    last_rule = ""
    last_work = ""
    last_prefix6 = ""

    for pno in range(13, 106):
        page = doc[pno]
        pix = page.get_pixmap(dpi=180)
        img = np.frombuffer(pix.samples, dtype=np.uint8).reshape(pix.height, pix.width, pix.n)
        if img.shape[2] == 4:
            img = img[:, :, :3]
        gray = img.mean(axis=2)
        h, w = gray.shape

        res, _ = ocr(img)
        if not res:
            continue

        boxes = []
        for box, txt, conf in res:
            cleaned = clean_watermark(txt)
            if not cleaned:
                continue
            xs = [pt[0] for pt in box]
            ys = [pt[1] for pt in box]
            boxes.append({
                "xc": sum(xs) / 4.0,
                "yc": sum(ys) / 4.0,
                "x0": min(xs),
                "x1": max(xs),
                "y0": min(ys),
                "y1": max(ys),
                "text": cleaned,
            })

        for b in boxes:
            t_nospace = re.sub(r"\s+", "", b["text"])
            m_app = re.match(r"^附录([A-Z])(.+)$", t_nospace)
            if m_app and len(m_app.group(2)) >= 3:
                cur_appendix = m_app.group(1)
                cur_chapter = f"附录{cur_appendix} {m_app.group(2)}"
            m_sec = re.match(r"^(?:续)?表([A-Z]\.\d+(?:\.\d+)?)(.*)$", t_nospace)
            if m_sec:
                sec_name = m_sec.group(2).split("(")[0].split("（")[0]
                cur_section = f"表{m_sec.group(1)} {sec_name}".strip()

        headers = sorted([b for b in boxes if "项目编码" in b["text"].replace(" ", "")], key=lambda b: b["yc"])
        if not headers:
            continue

        for hi, hdr in enumerate(headers):
            hdr_y = hdr["yc"]
            next_hdr_y = headers[hi + 1]["y0"] - 8 if hi + 1 < len(headers) else h * 0.94

            hdr_band = [b for b in boxes if abs(b["yc"] - hdr_y) < h * 0.025]
            col_centers: Dict[str, float] = {}
            for b in hdr_band:
                t = b["text"].replace(" ", "")
                if "项目编码" in t:
                    col_centers["code"] = b["xc"]
                elif "项目名称" in t:
                    col_centers["name"] = b["xc"]
                elif "项目特征" in t:
                    col_centers["feature"] = b["xc"]
                elif "单位" in t:
                    col_centers["unit"] = b["xc"]
                elif "规则" in t:
                    col_centers["rule"] = b["xc"]
                elif "工作内容" in t:
                    col_centers["work"] = b["xc"]

            if "code" not in col_centers or "name" not in col_centers:
                continue

            ordered_cols = sorted(col_centers.items(), key=lambda kv: kv[1])
            col_bounds: Dict[str, Tuple[float, float]] = {}
            for idx, (cname, xc) in enumerate(ordered_cols):
                left = 0.0 if idx == 0 else (ordered_cols[idx - 1][1] + xc) / 2.0
                right = float(w) if idx == len(ordered_cols) - 1 else (xc + ordered_cols[idx + 1][1]) / 2.0
                col_bounds[cname] = (left, right)

            # Use the actual header box x-span so we stay strictly inside the code column (avoid left page margin!)
            cx0 = max(0, int(hdr["x0"]))
            cx1 = min(w, int(hdr["x1"]))
            y_start = max(0, int(hdr["y1"] + 2))
            y_end = min(h, int(next_hdr_y))
            if cx1 <= cx0 or y_end <= y_start:
                continue

            code_strip = gray[y_start:y_end, cx0:cx1] < 235
            sep_ys = np.where(code_strip.mean(axis=1) > 0.72)[0] + y_start
            h_lines = cluster_1d(sep_ys, max_gap=3)
            if not h_lines or h_lines[0] - y_start > 15:
                h_lines = [y_start] + h_lines

            if len(h_lines) < 2:
                continue

            table_boxes = [b for b in boxes if hdr["y1"] < b["yc"] <= h_lines[-1] + 4]

            # Build per-row (ry0, ry1, code) bands, subdividing if any band accidentally has >1 code
            row_bands: List[Tuple[int, int, str]] = []
            c_left, c_right = col_bounds["code"]
            for ri in range(len(h_lines) - 1):
                ry0, ry1 = h_lines[ri], h_lines[ri + 1]
                if ry1 - ry0 < 15:
                    continue
                code_boxes = [
                    b for b in table_boxes
                    if ry0 - 2 <= b["yc"] <= ry1 + 2 and c_left <= b["xc"] <= c_right and normalize_ocr_code(b["text"])
                ]
                code_boxes.sort(key=lambda b: b["yc"])
                if not code_boxes:
                    continue
                if len(code_boxes) == 1:
                    row_bands.append((ry0, ry1, normalize_ocr_code(code_boxes[0]["text"]) or ""))
                else:
                    for ci, cb in enumerate(code_boxes):
                        sub_top = ry0 if ci == 0 else int((code_boxes[ci - 1]["yc"] + cb["yc"]) / 2.0)
                        sub_bot = ry1 if ci == len(code_boxes) - 1 else int((cb["yc"] + code_boxes[ci + 1]["yc"]) / 2.0)
                        row_bands.append((sub_top, sub_bot, normalize_ocr_code(cb["text"]) or ""))

            for ry0, ry1, code in row_bands:
                if not code:
                    continue
                if code[:6] != last_prefix6:
                    last_unit = ""
                    last_rule = ""
                    last_work = ""
                    last_prefix6 = code[:6]

                row_boxes = [b for b in table_boxes if ry0 - 2 <= b["yc"] <= ry1 + 2]

                def col_text(cname: str, joiner: str = "\n") -> str:
                    if cname not in col_bounds:
                        return ""
                    bl, br = col_bounds[cname]
                    matched = [b for b in row_boxes if bl <= b["xc"] <= br]
                    matched.sort(key=lambda b: (round(b["yc"] / 8), b["xc"]))
                    return joiner.join(b["text"] for b in matched).strip()

                name = re.sub(r"\s+", "", col_text("name", ""))
                feat = clean_multiline(col_text("feature", "\n"))
                raw_unit = col_text("unit", "")
                rule = clean_multiline(col_text("rule", "\n"))
                work = clean_multiline(col_text("work", "\n"))

                if raw_unit:
                    last_unit = raw_unit
                else:
                    raw_unit = last_unit

                if rule:
                    last_rule = rule
                else:
                    rule = last_rule

                if work:
                    last_work = work
                else:
                    work = last_work

                unit = normalize_unit(raw_unit, rule, name)

                if code not in records:
                    records[code] = (
                        "24清单",
                        "房屋建筑与装饰工程",
                        cur_appendix,
                        cur_chapter,
                        cur_section,
                        code,
                        name,
                        feat,
                        unit,
                        rule,
                        work,
                    )

        if (pno + 1) % 15 == 0:
            print(f"  24清单 progress: page {pno+1}/106, items={len(records)}", flush=True)

    print(f"24清单 extracted total: {len(records)} items", flush=True)
    return list(records.values())


def write_database(all_rows: List[Tuple]) -> None:
    os.makedirs(os.path.dirname(OUT_DB), exist_ok=True)
    if os.path.exists(OUT_DB):
        os.remove(OUT_DB)

    conn = sqlite3.connect(OUT_DB)
    try:
        cur = conn.cursor()
        cur.execute(
            """
            CREATE TABLE standard_boq_items (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                standard_version TEXT NOT NULL,
                specialty TEXT NOT NULL,
                appendix_code TEXT NOT NULL,
                chapter_name TEXT NOT NULL,
                section_name TEXT NOT NULL,
                code TEXT NOT NULL,
                name TEXT NOT NULL,
                feature_template TEXT NOT NULL,
                unit TEXT NOT NULL,
                calc_rule TEXT NOT NULL,
                work_content TEXT NOT NULL
            );
            """
        )
        cur.execute("CREATE INDEX idx_boq_std_ver_code ON standard_boq_items(standard_version, code);")
        cur.execute("CREATE INDEX idx_boq_std_ver_spec ON standard_boq_items(standard_version, specialty, chapter_name);")

        cur.executemany(
            """
            INSERT INTO standard_boq_items
            (standard_version, specialty, appendix_code, chapter_name, section_name, code, name, feature_template, unit, calc_rule, work_content)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
            """,
            all_rows,
        )
        conn.commit()
    finally:
        conn.close()


def main() -> int:
    doc13 = pymupdf.open(PDF_2013)
    rows13 = extract_2013(doc13)

    doc24 = pymupdf.open(PDF_2024)
    rows24 = extract_2024(doc24)

    all_rows = rows24 + rows13
    write_database(all_rows)

    print(f"\nSaved {len(all_rows)} total BOQ standards to {OUT_DB}", flush=True)
    conn = sqlite3.connect(OUT_DB)
    for row in conn.execute("SELECT standard_version, specialty, COUNT(*) FROM standard_boq_items GROUP BY standard_version, specialty ORDER BY standard_version, specialty"):
        print(" ", row)
    print("\nSample 24清单 rows:")
    for row in conn.execute("SELECT code, name, unit, chapter_name FROM standard_boq_items WHERE standard_version='24清单' LIMIT 8"):
        print(" ", row)
    print("\nSample 13清单 rows:")
    for row in conn.execute("SELECT code, name, unit, specialty FROM standard_boq_items WHERE standard_version='13清单' LIMIT 8"):
        print(" ", row)
    conn.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
