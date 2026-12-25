"""Condense the Unity NUnit XML, keeping all case names, outcomes and timings."""
import json
from pathlib import Path
import xml.etree.ElementTree as ET

here = Path(__file__).resolve().parent
logs = here.parents[3]/"Game/Logs"
for phase in ("EditMode","PlayMode"):
    base = logs/("base"+phase.removesuffix("Mode")+".xml")
    current = logs/("A416-"+phase+".xml")
    root = ET.parse(current).getroot()
    assert root.get("result")=="Passed" and root.get("total")==root.get("passed")
    cases = {test.get("fullname"):dict(result=test.get("result"),seconds=float(test.get("duration").replace(",",".")))
             for test in root.iter("test-case")}
    assert len(cases)==int(root.get("total"))
    if base.exists():
        original = {t.get("fullname") for t in ET.parse(base).iter("test-case")}
        assert original<=set(cases),original-set(cases)
    report = dict(platform=phase,unity="6000.3.31f1",passed=len(cases),result=root.get("result"),
                  seconds=float(root.get("duration").replace(",",".")),cases=cases)
    (here/"reports"/(phase+".json")).write_text(json.dumps(report,indent=2,ensure_ascii=False)+"\n",encoding="utf-8")
    print(phase,len(cases))
