"""Compare --layout-audit dumps against the local CCZ knowledge base."""
import json
import sys
from pathlib import Path

root = Path(__file__).resolve().parents[2] / "Knowledge-base-for-CCZ-mod"
folder = Path(sys.argv[1])
kinds = dict(UInt8="uint8", UInt16="uint16le", UInt32="uint32le", RawBytes="bytes", FixedString="fixed-string")
for version in ["6.4", "6.5", "6.6"]:
    snapshot = json.loads((folder / ("layout" + version.replace(".", "") + ".json")).read_text("utf-8"))
    knowledge = root / version / "data/structures/data-manager-physical-tables.json"
    entries = json.loads(knowledge.read_text("utf-8-sig"))["entries"]
    tables = {t["id"].split(".")[-1]: t for t in entries if t["variant"] == snapshot["VariantId"]}
    print(version, len(tables), len(snapshot["Tables"]), sum(len(t["Fields"]) for t in snapshot["Tables"]))
    for d in snapshot["Tables"]:
        key = d["Key"]
        t = tables.pop(key, None)
        if not d["Loaded"]:
            print(key, "not loaded")
        if not t:
            print(key, "missing from KB")
            continue
        for name, value in dict(fileName=d["FileName"], recordCount=d["RowCount"], stride=d["RowSize"],
                                beginId=d["BeginId"], recordCodec=d["RecordCodecKey"], capability=d["Capability"],
                                base=d["DataOffset"]).items():
            old = int((t["address"] or {}).get("value", "-1"), 0) if name == "base" else t.get(name)
            if old != value:
                print(key, name, old, value)
        fields = {f["name"]: f for f in t["fields"]}
        for f in d["Fields"]:
            old = fields.pop(f["Name"], {})
            before = (int(old.get("offset","-1"), 0), old.get("width"), old.get("type"), old.get("writePolicy"))
            after = (f["Offset"], f["Size"], kinds[f["Kind"]], f["Policy"])
            if before != after:
                print(key, f["Name"], before, after)
        if fields:
            print(key, "KB only", list(fields))
    print("KB only tables", list(tables))
