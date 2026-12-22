"""Offline, repository-only checks. Run from any directory with python3 scripts/audit.py."""
from collections import Counter
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET
import sys

root = Path(__file__).resolve().parents[1]
errors = []

def require(ok, label):
    if not ok:
        errors.append(label)

def files(base, suffixes):
    for p in sorted((root / base).rglob("*")):
        if p.suffix in suffixes and not set(p.relative_to(root).parts) & {"bin","obj","node_modules","build","wwwroot","dist",".gradle"}:
            yield p

def describe(path):
    return path.relative_to(root).as_posix()

def read(path):
    return path.read_text(encoding="utf-8-sig")

version = ET.parse(root / "src/Directory.Build.props").findtext("PropertyGroup/Version")
layout = {}
hotspots = []
for base, extensions in (("src",{".cs"}),("web/src",{".ts",".vue",".css"}),("android/app/src",{".kt",".java"}),("src",{".sql"}),("tests",{".cs",".mjs",".sql",".py"}),("web",{".mjs"}),("scripts",{".py",".sh"}),("ops",{".sh",".py",".sql"})):
    for p in files(base, extensions):
        code = read(p)
        label = p.parts[len(root.parts)+1] if base=="src" and p.suffix==".cs" else base+" "+p.suffix
        row = layout.setdefault(label,Counter())
        row["files"]+=1
        row["lines"]+=len(code.splitlines())
        if base in ("src","web/src") and len(code.splitlines())>=400:
            hotspots.append((describe(p),len(code.splitlines())))
        if base=="src" and p.suffix==".cs":
            require(not re.search(r"\bThread\.Sleep\s*\(|\.GetAwaiter\(\)\.GetResult\(|\basync\s+void\b|\.Execute(?:Scalar|Reader|NonQuery)\(\)",code),describe(p)+" 同步等待或同步数据库调用")
            if "ReadModels" in p.parts:
                require(not re.search(r"new\s+Db\s*\(\s*\w+\s*\)|\b(?:OpenConnectionAsync|ExecuteReaderAsync|ExecuteScalarAsync|ExecuteNonQueryAsync)\(\)",code),describe(p)+" 查询取消参数缺失")
        if p.suffix in (".vue",".ts"):
            row["intervals"]+=code.count("setInterval(")
            row["eventListeners"]+=code.count("addEventListener(")

for p in files("src",{".csproj"}):
    require(p.with_name("packages.lock.json").exists(),describe(p)+" 缺锁文件")
    require(ET.parse(p).find(".//Version") is None,describe(p)+" 存在独立版本号")
for p in ["ops/check-entry.sh","ops/deploy.py","scripts/release.sh","scripts/drill.sh","web/src/WorkspaceNav.vue","tests/launch.mjs","tests/platform.mjs","README.md"]:
    require(version in read(root/p),p+" 缺少当前版本")
sql = list(files("src/Hegu.MES.Infrastructure/Persistence/Migrations",{".sql"}))
require([int(p.name[:4]) for p in sql]==list(range(2,len(sql)+2)),"迁移序号不连续")
# Keep the assembly roots small without setting a line-count quota.
entry = read(root/"src/Hegu.MES.Api/Program.cs")
require(not re.search(r"\.Map(Get|Post|Put|Delete|Patch|Methods)\s*\(",entry),"Program.cs 直接注册 HTTP 业务接口")
app = read(root/"web/src/App.vue")
for needle in ("new HubConnectionBuilder(", "setInterval(", "function feed(", "function flush(", "function allowed("):
    require(needle not in app,"App.vue 再次承担模块职责 "+needle)
modules = {}
for area in ("Production", "Inventory", "Quality", "Purchasing"):
    paths=list(files("src/Hegu.MES.Application/Modules/"+area,{".cs"}))
    require(bool(paths),area+" 缺少独立业务用例")
    for p in paths:
        code=read(p)
        require(not re.search(r"\b(CommandExecution|ICommandSession|IUnitOfWork|JsonObject|JsonNode|JsonElement|IServiceProvider)\b",code),describe(p)+" 依赖通用命令或原始请求")
        require(not set(re.findall(r"\bModules\.(\w+)",code))-{area},describe(p)+" 跨模块引用实现")
        modules[describe(p)]=sorted(set(re.findall(r"\bI[A-Z]\w+\b",code)))
for area in ("production","quality","workspace"):
    for p in files("web/src/"+area,{".vue",".ts"}):
        code=read(p)
        links=re.findall(r"""\bfrom\s+['"](\.[^'"]+)['"]""",code)
        require(not any(x.endswith("/App.vue") for x in links),describe(p)+" 反向依赖工作台")
        if area in ("production","quality"):
            require(not any("/workspace/" in x for x in links),describe(p)+" 现场模块依赖工作台内部组件")
        modules[describe(p)]=links
print(json.dumps({"modules":modules,"version":version,"scope":layout,"schema":len(sql)+1,"largeFiles":sorted(hotspots,key=lambda x:-x[1]),"errors":errors},ensure_ascii=False,indent=2))
sys.exit(int(bool(errors)))
