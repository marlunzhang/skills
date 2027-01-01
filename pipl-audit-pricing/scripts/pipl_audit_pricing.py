import argparse
import json
import re
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

# 26 audit items with standard time Tᵢ (person-days) and system-dependency flag
AUDIT_ITEMS = [
    (1,  "个人信息处理活动的合法性", 0.4, True),
    (2,  "个人信息处理规则规范性", 0.8, True),
    (3,  "履行告知个人信息处理规则义务", 0.5, True),
    (4,  "共同处理个人信息", 0.5, True),
    (5,  "委托处理个人信息", 0.5, True),
    (6,  "因合并/重组等原因转移个人信息", 0.2, False),
    (7,  "向其他处理者提供个人信息", 0.5, True),
    (8,  "自动化决策处理个人信息", 0.9, True),
    (9,  "基于同意公开个人信息", 0.3, True),
    (10, "公共场所图像采集/身份识别设备", 0.4, True),
    (11, "处理已公开个人信息", 0.4, True),
    (12, "处理敏感个人信息", 1.1, True),
    (13, "不满十四周岁未成年人个人信息", 0.5, True),
    (14, "向境外提供个人信息", 0.3, True),
    (15, "个人信息删除权保障", 0.7, True),
    (16, "保障个人在个人信息处理活动中的权利", 0.3, True),
    (17, "解释说明处理规则", 0.3, True),
    (18, "内部管理制度和操作规程", 1.1, False),
    (19, "安全技术措施", 0.5, True),
    (20, "教育培训计划的制定和实施", 0.3, False),
    (21, "个人信息保护负责人", 0.4, False),
    (22, "个人信息保护影响评估", 0.4, "pia"),
    (23, "个人信息安全事件应急预案", 0.3, False),
    (24, "个人信息安全事件应急响应处置", 0.3, False),
    (25, "大型互联网平台规则", 0.3, False),
    (26, "个人信息保护社会责任报告", 0.3, False),
]

FIELD_RATE = 10000    # 现场实施 元/人天
OFFSITE_RATE = 5000   # 非现场实施 元/人天

SAMPLE = {
    "client_name": "示例客户（参照作业指导书案例）",
    "systems": [
        {
            "name": "用户端APP（含前端展示、后端接口）",
            "scenario_counts": {
                "1": 1, "2": 1, "3": 1, "4": 1, "5": 2, "6": 1,
                "7": 1, "8": 1, "9": 1, "10": 0, "11": 1, "12": 1,
                "13": 1, "14": 0, "15": 1, "16": 1, "17": 1, "18": 1,
                "19": 1, "20": 1, "21": 1, "22": 1, "23": 1,
                "24": 1, "25": 0, "26": 0
            }
        },
        {
            "name": "用户购物网站及后台订单管理系统",
            "scenario_counts": {
                "1": 1, "2": 1, "3": 1, "4": 0, "5": 0, "6": 1,
                "7": 1, "8": 1, "9": 1, "10": 0, "11": 1, "12": 1,
                "13": 1, "14": 0, "15": 1, "16": 1, "17": 1, "18": 1,
                "19": 1, "20": 1, "21": 1, "22": 1, "23": 1,
                "24": 1, "25": 0, "26": 0
            }
        },
    ],
    "prep_days": {"offsite": 5, "onsite": 5},
    "report_days": 15,
    "minor_audit_report": True,
    "remediation_rate": 0.20,
    "include_remediation": True,
    "notes": ["2系统、26项全覆盖，含未成年人专项审计包，整改按(B+B_专项)×20%预收。参照作业指导书附件1案例。"],
}


def parse_systems(data):
    """Parse system list or system_count from input."""
    systems = data.get("systems", [])
    if not systems:
        system_count = int(data.get("system_count", 1))
        systems = []
        for k in range(system_count):
            sc = {}
            for idx, _, ti, depends in AUDIT_ITEMS:
                if depends == "pia":
                    # For default r=1 on all items, i=22 is triggered (i=8,12 all have r=1)
                    sc[str(idx)] = 1
                else:
                    sc[str(idx)] = 1
            systems.append({"name": f"系统{k+1}", "scenario_counts": sc})
    return systems


def parse_scenario_counts(raw):
    """Parse scenario_counts from dict or JSON string."""
    if isinstance(raw, dict):
        return {str(k): int(v) for k, v in raw.items()}
    if isinstance(raw, str):
        try:
            d = json.loads(raw)
        except json.JSONDecodeError:
            return {}
        return {str(k): int(v) for k, v in d.items()}
    return {}


def to_rupiah(value):
    return value


def calculate(data):
    client_name = data.get("client_name", "未命名客户")
    prep_offsite = int(data.get("prep_days", {}).get("offsite", 5))
    prep_onsite = int(data.get("prep_days", {}).get("onsite", 5))
    report_days = int(data.get("report_days", 15))
    remediation_rate = float(data.get("remediation_rate", 0.20))
    include_remediation = data.get("include_remediation", True)
    minor_audit_report = bool(data.get("minor_audit_report", False))

    systems = parse_systems(data)

    # Calculate B stage: per-item person-day totals
    item_rows = []
    b_total_days = 0.0

    # Pre-parse all system scenario counts
    sys_scenarios = []
    for sys_info in systems:
        sys_scenarios.append(parse_scenario_counts(sys_info.get("scenario_counts", {})))

    # PIA trigger items: i=4,5,7,8,9,12,14
    PIA_TRIGGERS = {"4", "5", "7", "8", "9", "12", "14"}

    for idx, name, ti, depends_on_system in AUDIT_ITEMS:
        si = str(idx)

        if depends_on_system == "pia":
            total_r = 0
            for sc in sys_scenarios:
                if any(int(sc.get(t, 0)) > 0 for t in PIA_TRIGGERS):
                    total_r += int(sc.get(si, 1))
                else:
                    total_r += 0
        elif not depends_on_system:
            max_r = 0
            for sc in sys_scenarios:
                r = int(sc.get(si, 1))
                max_r = max(max_r, r)
            total_r = 1 if max_r > 0 else 0
        else:
            total_r = 0
            for sc in sys_scenarios:
                total_r += int(sc.get(si, 1))

        item_days = ti * total_r
        b_total_days += item_days
        item_rows.append((idx, name, ti, depends_on_system, total_r, item_days))

    b_fee = round(FIELD_RATE * b_total_days)

    # 未成年人专项审计包（可选，触发条件：出具未成年人专项审计报告）
    b_minor_days = 3.0 if minor_audit_report else 0.0
    b_minor_fee = round(b_minor_days * FIELD_RATE)

    # Stage A
    a_offsite = prep_offsite * OFFSITE_RATE
    a_onsite = prep_onsite * FIELD_RATE
    a_fee = a_offsite + a_onsite

    # Stage C
    c_fee = report_days * OFFSITE_RATE

    # Stage D（以 B + B_专项 为基数）
    if include_remediation:
        d_fee = round((b_fee + b_minor_fee) * remediation_rate)
    else:
        d_fee = 0

    total_fee = a_fee + b_fee + b_minor_fee + c_fee + d_fee
    discount_fee = round(total_fee * 0.95 / 1000) * 1000
    floor_fee = round(total_fee * 0.88 / 1000) * 1000

    total_man_days = prep_offsite + prep_onsite + b_total_days + b_minor_days + report_days
    if include_remediation:
        total_man_days += (b_total_days + b_minor_days) * remediation_rate

    return {
        "client_name": client_name,
        "systems": systems,
        "prep": {"offsite_days": prep_offsite, "onsite_days": prep_onsite, "fee": a_fee},
        "item_rows": item_rows,
        "b_total_days": b_total_days,
        "b_fee": b_fee,
        "minor_audit_report": minor_audit_report,
        "b_minor_days": b_minor_days,
        "b_minor_fee": b_minor_fee,
        "report_days": report_days,
        "c_fee": c_fee,
        "remediation_rate": remediation_rate,
        "d_fee": d_fee,
        "total_fee": total_fee,
        "discount_fee": discount_fee,
        "floor_fee": floor_fee,
        "total_man_days": total_man_days,
    }


def write_xlsx(data, result, output):
    try:
        from openpyxl import Workbook
        from openpyxl.styles import Alignment, Font, PatternFill, Border, Side
        from openpyxl.utils import get_column_letter
    except ImportError as exc:
        raise SystemExit("openpyxl is required to write xlsx output") from exc

    HDR_FILL = PatternFill("solid", fgColor="1F4E79")
    HDR_FONT = Font(name="Microsoft YaHei", size=10, bold=True, color="FFFFFF")
    BODY_FONT = Font(name="Microsoft YaHei", size=10)
    SUM_FILL = PatternFill("solid", fgColor="D9EAF7")
    THIN_BORDER = Border(
        left=Side(style="thin"), right=Side(style="thin"),
        top=Side(style="thin"), bottom=Side(style="thin")
    )

    def style_header(ws, row_num, max_col):
        for col in range(1, max_col + 1):
            cell = ws.cell(row=row_num, column=col)
            cell.fill = HDR_FILL
            cell.font = HDR_FONT

    def style_row(ws, row_num, max_col):
        for col in range(1, max_col + 1):
            cell = ws.cell(row=row_num, column=col)
            cell.font = BODY_FONT
            cell.border = THIN_BORDER

    wb = Workbook()

    # Sheet 1: 报价汇总
    ws = wb.active
    ws.title = "报价汇总"

    ws.merge_cells("A1:F1")
    ws.cell(row=1, column=1, value=f"个人信息保护合规审计费用测算 —— {result['client_name']}")
    ws.cell(row=1, column=1).font = Font(name="Microsoft YaHei", size=14, bold=True, color="1F4E79")

    formula = "F = A + B + C + D" if not result["minor_audit_report"] else "F = A + B + B_专项 + C + D"
    ws.cell(row=3, column=1, value=f"一、费用公式：{formula}")
    ws.cell(row=3, column=1).font = Font(name="Microsoft YaHei", size=11, bold=True)

    # Stage summary table
    stage_headers = ["阶段", "代号", "计费依据", "人天", "单价(元)", "金额(元)"]
    for ci, h in enumerate(stage_headers, 1):
        ws.cell(row=5, column=ci, value=h)
    style_header(ws, 5, 6)

    d_base = "B" if not result["minor_audit_report"] else "B+B_专项"
    stages = [
        ["审计准备阶段", "A", f"非现场{result['prep']['offsite_days']}天+现场{result['prep']['onsite_days']}天",
         result['prep']['offsite_days'] + result['prep']['onsite_days'], "5000/10000", result['prep']['fee']],
        ["审计实施阶段", "B", f"26项×{len(result['systems'])}系统",
         round(result['b_total_days'], 1), FIELD_RATE, result['b_fee']],
    ]
    if result["minor_audit_report"]:
        stages.append(["未成年人专项审计", "B_专项", "《未成年人网络保护条例》第31~34条",
                       3.0, FIELD_RATE, result["b_minor_fee"]])
    stages.append(["审计报告阶段", "C", "非现场",
                   result['report_days'], OFFSITE_RATE, result['c_fee']])
    stages.append(["审计整改阶段", "D", f"{d_base}×{result['remediation_rate']*100:.0f}%",
                   round((result['b_total_days'] + result['b_minor_days']) * result['remediation_rate'], 1), "-", result['d_fee']])

    for ri, row_data in enumerate(stages):
        for ci, val in enumerate(row_data):
            ws.cell(row=6 + ri, column=ci + 1, value=val)
        style_row(ws, 6 + ri, 6)

    # Total row
    total_row = 6 + len(stages)
    ws.cell(row=total_row, column=1, value="合计")
    ws.cell(row=total_row, column=2, value="F")
    ws.cell(row=total_row, column=5, value="")
    ws.cell(row=total_row, column=6, value=result['total_fee'])
    for col in range(1, 7):
        ws.cell(row=total_row, column=col).fill = SUM_FILL
        ws.cell(row=total_row, column=col).font = Font(name="Microsoft YaHei", size=10, bold=True)
        ws.cell(row=total_row, column=col).border = THIN_BORDER

    # Negotiation range
    ws.cell(row=total_row + 2, column=1, value="二、议价范围")
    ws.cell(row=total_row + 2, column=1).font = Font(name="Microsoft YaHei", size=11, bold=True)
    range_data = [
        ["标准报价", result['total_fee']],
        ["优惠报价（95%）", result['discount_fee']],
        ["控制版底线（88%）", result['floor_fee']],
    ]
    for ri, (label, val) in enumerate(range_data):
        ws.cell(row=total_row + 3 + ri, column=1, value=label)
        ws.cell(row=total_row + 3 + ri, column=2, value=val)
        style_row(ws, total_row + 3 + ri, 2)

    # Total man-days
    ws.cell(row=total_row + 7, column=1, value="三、总人日")
    ws.cell(row=total_row + 7, column=1).font = Font(name="Microsoft YaHei", size=11, bold=True)
    ws.cell(row=total_row + 8, column=1, value="合计人日")
    ws.cell(row=total_row + 8, column=2, value=round(result['total_man_days'], 1))
    ws.cell(row=total_row + 9, column=1, value="折算人日单价")
    ws.cell(row=total_row + 9, column=2, value=round(result['total_fee'] / result['total_man_days']) if result['total_man_days'] else 0)
    for r in (total_row + 8, total_row + 9):
        style_row(ws, r, 2)

    ws.column_dimensions['A'].width = 22
    ws.column_dimensions['B'].width = 18
    ws.column_dimensions['C'].width = 28
    ws.column_dimensions['D'].width = 14
    ws.column_dimensions['E'].width = 14
    ws.column_dimensions['F'].width = 16

    # Sheet 2: B阶段明细
    ws2 = wb.create_sheet("B阶段明细")
    detail_headers = ["i", "审计内容", "Tᵢ", "系统依赖", "Σr", "人天"]
    for ci, h in enumerate(detail_headers, 1):
        ws2.cell(row=1, column=ci, value=h)
    style_header(ws2, 1, 6)

    row = 2
    days_dep = 0
    days_indep = 0
    for idx, name, ti, dep, total_r, item_days in result['item_rows']:
        ws2.cell(row=row, column=1, value=idx)
        ws2.cell(row=row, column=2, value=name)
        ws2.cell(row=row, column=3, value=ti)
        ws2.cell(row=row, column=4, value="是" if dep == True else ("条件" if dep == "pia" else "否"))
        ws2.cell(row=row, column=5, value=total_r)
        ws2.cell(row=row, column=6, value=round(item_days, 2))
        style_row(ws2, row, 6)
        if dep:
            days_dep += item_days
        else:
            days_indep += item_days
        row += 1

    # Subtotals
    ws2.cell(row=row, column=1, value="")
    ws2.cell(row=row, column=2, value="系统依赖项小计(18项)")
    ws2.cell(row=row, column=6, value=round(days_dep, 1))
    style_row(ws2, row, 6)
    row += 1
    ws2.cell(row=row, column=1, value="")
    ws2.cell(row=row, column=2, value="不依赖系统项小计(8项)")
    ws2.cell(row=row, column=6, value=round(days_indep, 1))
    style_row(ws2, row, 6)
    row += 1
    ws2.cell(row=row, column=1, value="")
    ws2.cell(row=row, column=2, value="B阶段合计")
    ws2.cell(row=row, column=6, value=round(result['b_total_days'], 1))
    for col in range(1, 7):
        ws2.cell(row=row, column=col).fill = SUM_FILL
        ws2.cell(row=row, column=col).font = Font(name="Microsoft YaHei", size=10, bold=True)
        ws2.cell(row=row, column=col).border = THIN_BORDER
    row += 2
    ws2.cell(row=row, column=1, value="B阶段费用（元）")
    ws2.cell(row=row, column=2, value=result['b_fee'])
    ws2.cell(row=row, column=1).font = Font(name="Microsoft YaHei", size=10, bold=True)
    if result["minor_audit_report"]:
        row += 1
        ws2.cell(row=row, column=1, value="B_专项（未成年人专项审计包）费用（元）")
        ws2.cell(row=row, column=2, value=result['b_minor_fee'])
        ws2.cell(row=row, column=1).font = Font(name="Microsoft YaHei", size=10, bold=True)

    ws2.column_dimensions['A'].width = 6
    ws2.column_dimensions['B'].width = 42
    ws2.column_dimensions['C'].width = 8
    ws2.column_dimensions['D'].width = 10
    ws2.column_dimensions['E'].width = 8
    ws2.column_dimensions['F'].width = 12

    # Sheet 3: 系统与场景清单
    ws3 = wb.create_sheet("系统与场景清单")
    ws3.cell(row=1, column=1, value="系统名称")
    for ci in range(26):
        ws3.cell(row=1, column=2 + ci, value=ci + 1)
    style_header(ws3, 1, 27)

    for si, sys_info in enumerate(result['systems']):
        row = 2 + si
        ws3.cell(row=row, column=1, value=sys_info['name'])
        style_row(ws3, row, 27)
        sc = parse_scenario_counts(sys_info.get("scenario_counts", {}))
        for idx, _, _, _ in AUDIT_ITEMS:
            col = 1 + idx
            ws3.cell(row=row, column=col, value=int(sc.get(str(idx), 1)))

    ws3.column_dimensions['A'].width = 36

    # Sheet 4: 假设与边界
    ws4 = wb.create_sheet("假设与边界")
    notes = data.get("notes", [])
    ws4.cell(row=1, column=1, value="编号")
    ws4.cell(row=1, column=2, value="内容")
    style_header(ws4, 1, 2)
    for ni, note in enumerate(notes):
        ws4.cell(row=2 + ni, column=1, value=ni + 1)
        ws4.cell(row=2 + ni, column=2, value=note)
        style_row(ws4, 2 + ni, 2)
    ws4.column_dimensions['A'].width = 8
    ws4.column_dimensions['B'].width = 80

    for sheet in wb.worksheets:
        sheet.freeze_panes = sheet.cell(row=2, column=1)
        for row_obj in sheet.iter_rows():
            for cell in row_obj:
                if not cell.alignment or cell.alignment.vertical != "top":
                    cell.alignment = Alignment(vertical="top", wrap_text=True)

    wb.save(output)
    normalize_font_order(Path(output))


def normalize_font_order(path):
    """Make openpyxl font XML pass officecli's stricter schema validator."""
    order = [
        "b", "i", "strike", "outline", "shadow", "condense", "extend",
        "sz", "color", "name", "family", "scheme", "u", "vertAlign", "charset",
    ]

    def reorder_font(match):
        body = match.group(1)
        tag_map = {}
        for tag in re.finditer(r"<([A-Za-z]+)(?:\s[^>]*)?/>", body):
            tag_map.setdefault(tag.group(1), []).append(tag.group(0))
        parts = []
        for tag_name in order:
            parts.extend(tag_map.get(tag_name, []))
        for tag_name, tags in tag_map.items():
            if tag_name not in order:
                parts.extend(tags)
        return "<font>" + "".join(parts) + "</font>"

    temp_path = path.with_suffix(".tmp.xlsx")
    with ZipFile(path, "r") as source, ZipFile(temp_path, "w", ZIP_DEFLATED) as target:
        for item in source.infolist():
            data = source.read(item.filename)
            if item.filename == "xl/styles.xml":
                text = data.decode("utf-8")
                text = re.sub(r"<font>(.*?)</font>", reorder_font, text)
                data = text.encode("utf-8")
            target.writestr(item, data)
    temp_path.replace(path)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", help="JSON input file")
    parser.add_argument("--output", help="Output .xlsx path")
    parser.add_argument("--sample", action="store_true", help="Print sample JSON")
    args = parser.parse_args()

    if args.sample:
        print(json.dumps(SAMPLE, ensure_ascii=False, indent=2))
        return

    if not args.input:
        raise SystemExit("Provide --input quote.json or use --sample")

    data = json.loads(Path(args.input).read_text(encoding="utf-8"))
    result = calculate(data)
    print(json.dumps({
        "client_name": result["client_name"],
        "prep_fee": result["prep"]["fee"],
        "b_total_days": round(result["b_total_days"], 1),
        "b_fee": result["b_fee"],
        "b_minor_fee": result["b_minor_fee"],
        "c_fee": result["c_fee"],
        "d_fee": result["d_fee"],
        "total_fee": result["total_fee"],
        "discount_fee": result["discount_fee"],
        "floor_fee": result["floor_fee"],
        "total_man_days": round(result["total_man_days"], 1),
        "unit_day_rate": round(result["total_fee"] / result["total_man_days"]) if result["total_man_days"] else 0,
    }, ensure_ascii=False, indent=2))

    if args.output:
        write_xlsx(data, result, args.output)
        print(args.output)


if __name__ == "__main__":
    main()
