import sys
r=sys.argv[1]
p=r+'/src/Mira.Desktop/Checks/MainWindow.ServerCheck.cs'; s=open(p,encoding='utf-8-sig',newline='').read()
a='''var output = Path.GetFullPath(_args[Array.IndexOf(_args, "--server-check") + 1]); Directory.CreateDirectory(output);'''
assert s.count(a)==1; s=s.replace(a,a+'''\r\n        if (Environment.GetEnvironmentVariable("MIRA_TRIAL") is { Length: > 0 }) { await RunTrialAsync(output); return; }'''); open(p,'w',encoding='utf-8',newline='').write(s)
