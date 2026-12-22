import csv,io,os,sys,zipfile
from pathlib import Path
root=Path(os.environ['MES_LAB'])
assert root.name.startswith('drill-') and root.parent.name=='.local'
if sys.argv[1]=='prepare':
    with zipfile.ZipFile(root/'in.xlsx','w',zipfile.ZIP_DEFLATED,compresslevel=1) as z:
        z.writestr('xl/workbook.xml','<workbook><sheets><sheet name="MES"/></sheets></workbook>')
        with z.open('xl/worksheets/sheet1.xml','w') as f:
            f.write(b'<worksheet><sheetData>')
            fields=['类型','批号或工单号','客商名称','物料或产品编码','数量','生产日期','收货日或计划日','仓区','产线号']
            for i in range(500001):
                row=fields if i==0 else ['计划工单','PERF-'+str(i),'','MIX',100,'','2026-01-01','',1+i%15]
                f.write((f'<row r="{i+1}">'+''.join(f'<c r="{chr(65+j)}{i+1}" t="inlineStr"><is><t>{v}</t></is></c>' for j,v in enumerate(row) if v)+'</row>').encode())
            f.write(b'</sheetData></worksheet>')
else:
    n=0
    with zipfile.ZipFile(root/'out.zip') as z:
        assert len(z.namelist())==10
        for name in z.namelist():
            with z.open(name) as f:
                lines=io.TextIOWrapper(f,'utf-8-sig')
                assert next(lines).startswith('"操作号"')
                for line in lines:
                    assert line.startswith(f'"H-{5000000-n}",')
                    n+=1
    assert n==5000000
    print('Verified all 5,000,000 event IDs over 10 CSV parts')
