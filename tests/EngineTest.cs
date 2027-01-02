using System; using System.IO; using System.Linq; using System.Collections.Generic; using Kemas; using System.Runtime.InteropServices;
[System.Runtime.Serialization.DataContract]
class QuarantineJournalFixture {
  [System.Runtime.Serialization.DataMember] public int Version;
  [System.Runtime.Serialization.DataMember] public string Id, OriginalPath, Digest;
  [System.Runtime.Serialization.DataMember] public long Length;
  [System.Runtime.Serialization.DataMember] public ulong VolumeSerial, FileIdLow, FileIdHigh, ParentVolumeSerial, ParentIdLow, ParentIdHigh;
}
class T {
  static List<string> CleanTargetsDefaults(){ return Cleaner.CreateTargets().Where(x=>x.Default).Select(x=>x.Key).ToList(); }
  static IEnumerable<TItem> IncompleteProvider<TItem>(TItem first) { yield return first; throw new IOException("fixture provider failed"); }
  static int fails=0;
  static void Check(bool ok, string what){ Console.WriteLine((ok?"PASS ":"FAIL ")+what); if(!ok) fails++; }
  // S02 contract: production maintenance lease must exclude a second process
  // and same-thread re-entry, but allow a new owner after release/exception.
  // Reflection permits an actual RED run before the production boundary exists.
  static IDisposable TryMaintenanceLease(string scope) {
    var type=typeof(App).Assembly.GetType("Kemas.MaintenanceGate");
    if (type==null) return null;
    var method=type.GetMethod("TryAcquire", System.Reflection.BindingFlags.Static |
      System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
      null, new[]{typeof(string)}, null);
    return method==null ? null : method.Invoke(null,new object[]{scope}) as IDisposable;
  }
  static int ProbeMaintenanceLease(string scope) {
    using (var lease=TryMaintenanceLease(scope)) { return lease==null ? 2 : 0; }
  }
  static int RunMaintenanceProbe(string scope) {
    var exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
    using(var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,
      "--maintenance-probe "+scope) { UseShellExecute=false, CreateNoWindow=true })) {
      if (!proc.WaitForExit(10000)) { proc.Kill(); return -1; }
      return proc.ExitCode;
    }
  }
  // Exercise the actual scheduled-entry wrapper with a harmless synthetic
  // worker, never the real cleaner. The production wrapper contract is RED first.
  static int RunScheduledFixture(Func<int> work) {
    var method=typeof(AutoClean).GetMethod("Run", System.Reflection.BindingFlags.Static |
      System.Reflection.BindingFlags.NonPublic, null, new[]{typeof(Func<int>)}, null);
    return method==null ? -99 : (int)method.Invoke(null,new object[]{work});
  }
  static int RunScheduledChild() {
    var exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
    using(var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,
      "--scheduled-lease-fixture") { UseShellExecute=false, CreateNoWindow=true })) {
      if (!proc.WaitForExit(10000)) { proc.Kill(); return -1; }
      return proc.ExitCode;
    }
  }
  // Read-only actual task query plus synthetic delete adapter; never touch existing user tasks.
  static bool? DisableTaskFixture(string name,Func<string,bool?> query,Func<string,int> delete) {
    var method=typeof(Tasks).GetMethod("DisableVerified",System.Reflection.BindingFlags.Static |
      System.Reflection.BindingFlags.NonPublic,null,new[]{typeof(string),typeof(Func<string,bool?>),typeof(Func<string,int>)},null);
    return method==null ? (bool?)null : (bool)method.Invoke(null,new object[]{name,query,delete});
  }
  static bool? TaskPresenceFixture(string name) {
    var method=typeof(Tasks).GetMethod("ReadTaskPresence",System.Reflection.BindingFlags.Static |
      System.Reflection.BindingFlags.NonPublic,null,new[]{typeof(string)},null);
    return method==null ? (bool?)null : (bool?)method.Invoke(null,new object[]{name});
  }
  static void SchedulerDisableChecks() {
    string name="KEMAS-Test-NotRegistered-"+Guid.NewGuid().ToString("N");
    var calls=new List<string>();
    Func<string,int> neverDelete=n=>{calls.Add("delete:"+n);return 0;};
    Check(DisableTaskFixture(name,n=>{calls.Add("query:"+n);return false;},neverDelete)==true &&
      calls.SequenceEqual(new[]{"query:"+name}),"S02 scheduler disable idempotent verified absence avoids delete");
    calls.Clear();
    Check(DisableTaskFixture(name,n=>{calls.Add("query:"+n);return null;},neverDelete)==false &&
      calls.SequenceEqual(new[]{"query:"+name}),"S02 scheduler disable refuses unknown initial state");
    calls.Clear();
    int queries=0;
    Check(DisableTaskFixture(name,n=>{calls.Add("query:"+n);return ++queries==1;},
      n=>{calls.Add("delete:"+n);return 0;})==true &&
      calls.SequenceEqual(new[]{"query:"+name,"delete:"+name,"query:"+name}),"S02 scheduler disable verifies named task absence after delete");
    calls.Clear();
    Check(DisableTaskFixture(name,n=>{calls.Add("query:"+n);return true;},n=>{calls.Add("delete:"+n);return 1;})==false &&
      calls.SequenceEqual(new[]{"query:"+name,"delete:"+name,"query:"+name}),"S02 scheduler disable reports delete failure with task remaining");
    Check(DisableTaskFixture(name,n=>true,n=>0)==false,"S02 scheduler disable rejects false successful exit while task remains");
    queries=0;
    Check(DisableTaskFixture(name,n=>++queries==1?(bool?)true:null,n=>0)==false,
      "S02 scheduler disable rejects unknown post-delete state");
    queries=0;
    Check(DisableTaskFixture(name,n=>++queries==1,n=>1)==true,
      "S02 scheduler disable accepts verified absence even when delete raced with another removal");
    Check(DisableTaskFixture(name,n=>throw new IOException("synthetic query failure"),n=>0)==false &&
      DisableTaskFixture(name,n=>true,n=>throw new IOException("synthetic delete failure"))==false,
      "S02 scheduler disable fails closed on adapter exceptions");
    Check(TaskPresenceFixture(name)==false,"S02 Windows Task Scheduler read-only probe recognizes unique missing task");
  }
  static int Main(string[] args){
    if (args.Length==1 && args[0]=="--scheduled-lease-fixture")
      return RunScheduledFixture(()=>17);
    if (args.Length==2 && args[0]=="--maintenance-probe") return ProbeMaintenanceLease(args[1]);
    SchedulerDisableChecks();
    // Unique fixture name: no contact with the real app or user data.
    string gateScope="KEMAS-test-"+Guid.NewGuid().ToString("N");
    bool acquired=false, excludesReentry=false, excludesOtherProcess=false;
    using (var lease=TryMaintenanceLease(gateScope)) {
      acquired=lease!=null;
      if (acquired) {
        using (var nested=TryMaintenanceLease(gateScope)) { excludesReentry=nested==null; }
        excludesOtherProcess=RunMaintenanceProbe(gateScope)==2;
      }
    }
    Check(acquired, "S02 maintenance gate permits the first owner");
    Check(excludesReentry, "S02 maintenance gate refuses reentrant operations");
    Check(excludesOtherProcess, "S02 maintenance gate refuses another process while held");
    Check(RunMaintenanceProbe(gateScope)==0, "S02 maintenance gate releases for a new process");
    bool exceptionReleased=false;
    try {
      using(var lease=TryMaintenanceLease(gateScope)) {
        if (lease!=null) throw new InvalidOperationException("synthetic worker failure");
      }
    } catch(InvalidOperationException) { exceptionReleased=RunMaintenanceProbe(gateScope)==0; }
    Check(exceptionReleased, "S02 maintenance gate releases after a worker exception");
    // Use the actual user's SID lease on this isolated Windows CI runner.
    // The injected worker only increments a local integer; no cleaner, history,
    // notifications, settings save or file changes run in any probe.
    int scheduledCalls=0, busyResult=-99, childBusy=-99;
    using (var lease=MaintenanceGate.TryAcquire()) {
      Check(lease!=null, "S02 scheduled test acquired real SID lease");
      if (lease!=null) {
        busyResult=RunScheduledFixture(()=>{ scheduledCalls++; return 17; });
        childBusy=RunScheduledChild();
      }
    }
    Check(busyResult==2 && scheduledCalls==0, "S02 scheduled gate refuses busy entry without calling worker");
    Check(childBusy==2, "S02 scheduled entry refuses competing process with same SID");
    Check(RunScheduledFixture(()=>{ scheduledCalls++; return 17; })==17 && scheduledCalls==1,
      "S02 scheduled gate calls worker once and preserves result when free");
    Check(RunScheduledFixture(()=>{ throw new InvalidOperationException("synthetic scheduled failure"); })==1,
      "S02 scheduled worker exception reports nonzero failure");
    Check(RunScheduledChild()==17, "S02 scheduled gate releases after exception and permits next process");
    string root=Path.Combine(Path.GetTempPath(),"kemas-tests-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
    // --- custom rules
    var rules=new List<OrgRule>{ new OrgRule("Gambar Saya", ".JPG, png;*.webp"), new OrgRule("Projek/Edit", "prproj aep"), new OrgRule("", "zip") };
    var map=Organizer.BuildMap(rules);
    Check(map[".jpg"]=="Gambar Saya" && map[".PNG"]=="Gambar Saya" && map[".webp"]=="Gambar Saya", "custom rule names + mixed separators");
    Check(map[".prproj"]=="Projek-Edit", "invalid folder chars sanitized: "+map[".prproj"]);
    Check(!map.ContainsKey(".zip"), "empty rule name ignored");
    // --- plan / run / undo
    var dl=Path.Combine(root,"Downloads"); Directory.CreateDirectory(dl);
    foreach(var n in new[]{"a.jpg","b.PNG","c.prproj","d.zip","e.crdownload","f.lnk","g"}) { var p=Path.Combine(dl,n); File.WriteAllText(p,"x"); File.SetLastWriteTime(p,new DateTime(2026,3,5)); }
    File.WriteAllText(Path.Combine(dl,"new.jpg"),"fresh");
    var folders=new List<OrgFolder>{ new OrgFolder("Downloads",dl,true,false) };
    var plan=Organizer.Plan(folders,rules,"Lain-lain",0);
    Check(plan.Count==5, "plan skips partial downloads, shortcuts, brand-new files ("+plan.Count+")");
    Check(plan.Any(p=>p.File=="d.zip" && p.Destination.EndsWith("Lain-lain")), "unknown types go to custom 'others' name");
    Directory.CreateDirectory(Path.Combine(dl,"Gambar Saya")); File.WriteAllText(Path.Combine(dl,"Gambar Saya","a.jpg"),"old");
    File.Delete(Path.Combine(dl,"c.prproj"));
    AppInfoOverride();
    var res=Organizer.Run(plan,()=>false,null);
    Check(res.Moved==4 && res.Skipped.Count==1 && res.Skipped[0].StartsWith("c.prproj|"), "run: moved 4, missing file reported ("+string.Join(",",res.Skipped)+")");
    Check(File.Exists(Path.Combine(dl,"Gambar Saya","a (1).jpg")), "name clash -> 'a (1).jpg'");
    var und=Organizer.Undo(res.UndoFile,null);
    Check(und.Moved==4 && File.Exists(Path.Combine(dl,"a.jpg")) && File.ReadAllText(Path.Combine(dl,"Gambar Saya","a.jpg"))=="old", "undo restores files, keeps pre-existing file");
    Check(!Directory.Exists(Path.Combine(dl,"Lain-lain")), "undo removes folders it emptied");
    // --- undo checkpoints: a conflict must not consume the recovery record
    var tx=Path.Combine(root,"retry"); var outDir=Path.Combine(tx,"Sorted"); Directory.CreateDirectory(tx);
    var srcA=Path.Combine(tx,"conflict.txt"); var srcB=Path.Combine(tx,"clear.txt");
    File.WriteAllText(srcA,"original"); File.WriteAllText(srcB,"other");
    var moved=Organizer.Run(new List<PlanItem> {
        new PlanItem { Source=srcA, DestDir=outDir, File="conflict.txt" },
        new PlanItem { Source=srcB, DestDir=outDir, File="clear.txt" } },null,null);
    Check(moved.Moved==2 && File.Exists(moved.UndoFile) && Organizer.UndoCount(moved.UndoFile)==2, "moves have a persistent recovery journal");
    File.WriteAllText(srcA,"newer file");
    var partial=Organizer.Undo(moved.UndoFile,null);
    Check(partial.Moved==1 && partial.Skipped.Count==1 && Organizer.UndoCount(moved.UndoFile)==1 && File.ReadAllText(srcA)=="newer file" && File.ReadAllText(srcB)=="other", "partial undo preserves both files and retries only the blocked entry");
    File.Delete(srcA);
    var retry=Organizer.Undo(moved.UndoFile,null);
    Check(retry.Moved==1 && retry.UndoFile==null && File.ReadAllText(srcA)=="original" && !File.Exists(moved.UndoFile), "retry restores remaining item and retires journal");
    var atomic=Path.Combine(root,"settings-fixture.json");
    DurableText.Write(atomic,"first");
    DurableText.Write(atomic,"changed",atomic+".bak");
    Check(File.ReadAllText(atomic)=="changed" && File.ReadAllText(atomic+".bak")=="first", "atomic write retains previous settings");
    Check(Cleaner.CreateTargets().Where(item=>new[]{"recycle","prefetch","winupdate"}.Contains(item.Key)).All(Cleaner.ManualOnly), "optional system categories excluded from unattended cleaning");
    // --- date folders
    var dplan=Organizer.Plan(new List<OrgFolder>{ new OrgFolder("D",dl,true,true) },rules,"x",1);
    Check(dplan.All(p=>p.Destination.EndsWith("2026-03")), "date format 2026-03");
    // --- S01: retained originals cannot be selected, even by a bulk selection request.
    // The current scan represents a retained row only by its Copy label. The new
    // explicit IsRetainedCopy metadata is read via reflection during the RED run
    // so the test compiles against the old model and exercises its real setter.
    var retainedProperty=typeof(ModRow).GetProperty("IsRetainedCopy");
    foreach (int copies in new[]{2,3}) {
      var dupRoot=Path.Combine(root,"duplicate-"+copies); Directory.CreateDirectory(dupRoot);
      var group=new List<ModRow>();
      for (int i=0;i<copies;i++) {
        var file=Path.Combine(dupRoot,"copy-"+i+".bin"); File.WriteAllText(file,"synthetic duplicate");
        var row=new ModRow { C0=Path.GetFileName(file), C3="#1", C4=i==0?"Original (oldest)":"Duplicate", Tag=file, Num=new FileInfo(file).Length };
        if (retainedProperty!=null) retainedProperty.SetValue(row,i==0,null);
        group.Add(row);
      }
      group[0].Sel=true;
      Check(!group[0].Sel, "S01 retained original rejects direct selection ("+copies+" copies)");
      foreach (var row in group) row.Sel=true;
      Check(!group[0].Sel && group.Skip(1).All(row=>row.Sel), "S01 bulk request selects only duplicate copies ("+copies+" copies)");
    }
    // --- S01: execution must revalidate the retained original and selected copy.
    // The production duplicate action is exercised with only its shell boundary
    // substituted. No shell recycle or personal-file enumeration runs in this test.
    var actionRoot=Path.Combine(root,"duplicate-action"); Directory.CreateDirectory(actionRoot);
    var retainedPath=Path.Combine(actionRoot,"original.bin");
    var candidatePath=Path.Combine(actionRoot,"copy.bin");
    var sameBytes=new byte[1024*1024]; sameBytes[0]=11;
    var differentBytes=(byte[])sameBytes.Clone(); differentBytes[0]=12;
    Func<string,string,ModRow> scannedAction=(originalPath,copyPath)=>{
      var scanned=FileOps.FindDuplicateRows(new[]{new FileInfo(originalPath),new FileInfo(copyPath)},()=>false,(en,ms)=>en);
      var selected=scanned.Single(item=>!item.IsRetainedCopy && (string)item.Tag==copyPath && item.DuplicateRetainedPath==originalPath);
      selected.Sel=true; return selected;
    };
    int recycleCalls=0; string[] requestedPaths=null;
    Func<IEnumerable<string>,bool> shellBoundary=paths=>{ recycleCalls++; requestedPaths=paths.ToArray(); return true; };
    File.WriteAllBytes(retainedPath,sameBytes); File.WriteAllBytes(candidatePath,sameBytes);
    File.SetLastWriteTimeUtc(retainedPath,DateTime.UtcNow.AddDays(-2));
    var actionRow=scannedAction(retainedPath,candidatePath);
    Check(FileOps.RecycleDuplicate(actionRow,shellBoundary) && recycleCalls==1 && requestedPaths.SequenceEqual(new[]{candidatePath}),
          "S01 unchanged duplicate reaches recycle boundary, never original");
    recycleCalls=0; File.WriteAllBytes(candidatePath,differentBytes);
    Check(!FileOps.RecycleDuplicate(actionRow,shellBoundary) && recycleCalls==0,
          "S01 changed candidate of equal size skips recycle");
    File.WriteAllBytes(candidatePath,sameBytes); File.WriteAllBytes(retainedPath,differentBytes); recycleCalls=0;
    Check(!FileOps.RecycleDuplicate(actionRow,shellBoundary) && recycleCalls==0,
          "S01 changed retained original of equal size skips recycle");
    File.Delete(retainedPath); recycleCalls=0;
    Check(!FileOps.RecycleDuplicate(actionRow,shellBoundary) && recycleCalls==0,
          "S01 missing retained original skips recycle");
    // --- S01: a different path may not represent an independent physical copy.
    File.WriteAllBytes(retainedPath,sameBytes); File.WriteAllBytes(candidatePath,sameBytes);
    File.SetLastWriteTimeUtc(retainedPath,DateTime.UtcNow.AddDays(-2));
    actionRow=scannedAction(retainedPath,candidatePath);
    var hardAlias=Path.Combine(actionRoot,"z-hard-alias.bin");
    using (var hp=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c mklink /H \"" + hardAlias + "\" \"" + retainedPath + "\"") { UseShellExecute=false, CreateNoWindow=true })) {
      hp.WaitForExit();
      Check(hp.ExitCode==0 && File.Exists(hardAlias), "S01 synthetic hard-link fixture created");
    }
    var aliasRow=scannedAction(retainedPath,hardAlias); recycleCalls=0;
    Check(!FileOps.RecycleDuplicate(aliasRow,shellBoundary) && recycleCalls==0 && File.Exists(retainedPath),
          "S01 hard-link alias of retained file must not reach recycle");
    actionRow.Tag=retainedPath; recycleCalls=0;
    Check(!FileOps.RecycleDuplicate(actionRow,shellBoundary) && recycleCalls==0,
          "S01 same retained path skips recycle");
    var redirectTarget=Path.Combine(actionRoot,"real-folder"); Directory.CreateDirectory(redirectTarget);
    var insidePath=Path.Combine(redirectTarget,"inside.bin"); File.WriteAllBytes(insidePath,sameBytes);
    var dupJunction=Path.Combine(actionRoot,"redirect-folder");
    using (var jp2=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c mklink /J \"" + dupJunction + "\" \"" + redirectTarget + "\"") { UseShellExecute=false, CreateNoWindow=true })) {
      jp2.WaitForExit();
      Check(jp2.ExitCode==0 && Directory.Exists(dupJunction), "S01 synthetic duplicate junction fixture created");
    }
    try {
      var redirectedCandidate=scannedAction(retainedPath,insidePath);
      redirectedCandidate.Tag=Path.Combine(dupJunction,"inside.bin"); recycleCalls=0;
      Check(!FileOps.RecycleDuplicate(redirectedCandidate,shellBoundary) && recycleCalls==0,
            "S01 candidate through redirected ancestor skips recycle");
      File.SetLastWriteTimeUtc(insidePath,DateTime.UtcNow.AddDays(-2));
      var redirectedRetained=scannedAction(insidePath,candidatePath);
      redirectedRetained.DuplicateRetainedPath=Path.Combine(dupJunction,"inside.bin"); recycleCalls=0;
      Check(!FileOps.RecycleDuplicate(redirectedRetained,shellBoundary) && recycleCalls==0,
            "S01 retained file through redirected ancestor skips recycle");
    } finally { if (Directory.Exists(dupJunction)) Directory.Delete(dupJunction); }
    actionRow.Tag=candidatePath; actionRow.DuplicateRetainedPath=retainedPath;
    using (var duplicateLock=new FileStream(candidatePath,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
      recycleCalls=0;
      Check(!FileOps.RecycleDuplicate(actionRow,shellBoundary) && recycleCalls==0,
            "S01 unreadable locked candidate skips recycle");
    }
    using (var originalLock=new FileStream(retainedPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
      recycleCalls=0;
      Check(!FileOps.RecycleDuplicate(actionRow,shellBoundary) && recycleCalls==0,
            "S01 unreadable locked retained file skips recycle");
    }
    // --- S01: compare against the actual scan snapshot, not just the two current paths.
    var snapshotRoot=Path.Combine(root,"duplicate-snapshot"); Directory.CreateDirectory(snapshotRoot);
    var snapshotOriginal=Path.Combine(snapshotRoot,"oldest.bin");
    var snapshotCopy=Path.Combine(snapshotRoot,"copy.bin");
    var snapshotParked=Path.Combine(snapshotRoot,"parked.bin");
    var snapshotReplacement=Path.Combine(snapshotRoot,"new.bin");
    var snapshotBytes=new byte[1024*1024]; snapshotBytes[0]=42;
    File.WriteAllBytes(snapshotOriginal,snapshotBytes); File.WriteAllBytes(snapshotCopy,snapshotBytes);
    File.SetLastWriteTimeUtc(snapshotOriginal,DateTime.UtcNow.AddDays(-2));
    File.SetLastWriteTimeUtc(snapshotCopy,DateTime.UtcNow.AddDays(-1));
    Func<List<ModRow>> scanSynthetic=()=>FileOps.FindDuplicateRows(new[]{new FileInfo(snapshotOriginal),new FileInfo(snapshotCopy)},()=>false,(en,ms)=>en);
    var snapshotRows=scanSynthetic();
    var snapshotRow=snapshotRows.FirstOrDefault(snapshotItem=>!snapshotItem.IsRetainedCopy);
    Check(snapshotRows.Count==2 && snapshotRows.Count(snapshotItem=>snapshotItem.IsRetainedCopy)==1 && snapshotRow!=null &&
          snapshotRow.DuplicateRetainedPath==snapshotOriginal && (string)snapshotRow.Tag==snapshotCopy,
          "S01 real scan assigns retained path in synthetic two-copy group");
    if (snapshotRow!=null) snapshotRow.Sel=true;
    recycleCalls=0;
    Check(FileOps.RecycleDuplicate(snapshotRow,shellBoundary) && recycleCalls==1 && requestedPaths.SequenceEqual(new[]{snapshotCopy}),
          "S01 unchanged scanned pair reaches recycle boundary");
    // Create the new identity while the old file still exists (avoid possible ID reuse).
    File.WriteAllBytes(snapshotReplacement,snapshotBytes);
    File.Move(snapshotCopy,snapshotParked); File.Move(snapshotReplacement,snapshotCopy); recycleCalls=0;
    Check(!FileOps.RecycleDuplicate(snapshotRow,shellBoundary) && recycleCalls==0,
          "S01 identical-byte replacement candidate after scan skips recycle");
    File.Delete(snapshotCopy); File.Move(snapshotParked,snapshotCopy);
    snapshotRow=scanSynthetic().FirstOrDefault(snapshotItem=>!snapshotItem.IsRetainedCopy);
    if (snapshotRow!=null) snapshotRow.Sel=true;
    File.WriteAllBytes(snapshotReplacement,snapshotBytes);
    File.Move(snapshotOriginal,snapshotParked); File.Move(snapshotReplacement,snapshotOriginal); recycleCalls=0;
    Check(!FileOps.RecycleDuplicate(snapshotRow,shellBoundary) && recycleCalls==0,
          "S01 identical-byte replacement retained original after scan skips recycle");
    File.Delete(snapshotOriginal); File.Move(snapshotParked,snapshotOriginal);
    snapshotRow=scanSynthetic().FirstOrDefault(snapshotItem=>!snapshotItem.IsRetainedCopy);
    if (snapshotRow!=null) snapshotRow.Sel=true;
    snapshotBytes[0]=43; File.WriteAllBytes(snapshotOriginal,snapshotBytes); File.WriteAllBytes(snapshotCopy,snapshotBytes); recycleCalls=0;
    Check(!FileOps.RecycleDuplicate(snapshotRow,shellBoundary) && recycleCalls==0,
          "S01 equal-size matching contents changed on both paths after scan skips recycle");
    // --- S01: a vanished target is a skipped action, not a successful recycle.
    // Substitute only the native shell for mixed and valid requests. No actual
    // recycle or delete is attempted on an existing file by these assertions.
    var recycleFixture=Path.Combine(root,"recycle-request"); Directory.CreateDirectory(recycleFixture);
    var recyclePresent=Path.Combine(recycleFixture,"present.bin"); File.WriteAllBytes(recyclePresent,sameBytes);
    var recycleMissing=Path.Combine(recycleFixture,"missing.bin");
    int nativeCalls=0; string[] nativePaths=null;
    Func<List<string>,bool> nativeBoundary=items=>{ nativeCalls++; nativePaths=items.ToArray(); return true; };
    Check(FileOps.RecycleWithShell(new[]{recyclePresent},nativeBoundary) && nativeCalls==1 &&
          nativePaths.SequenceEqual(new[]{recyclePresent}), "S01 existing recycle request hands exact path to native boundary");
    nativeCalls=0;
    Check(!FileOps.Recycle(new[]{recycleMissing}), "S01 vanished single recycle target is not reported as success");
    Check(!FileOps.RecycleWithShell(new[]{recyclePresent,recycleMissing},nativeBoundary) && nativeCalls==0 &&
          File.Exists(recyclePresent), "S01 mixed missing recycle request skips entire request before native boundary");
    Check(!FileOps.RecycleWithShell(new[]{recyclePresent},items=>false), "S01 native recycle failure is not reported as success");
    // SHFileOperation ignores undo for non-fully-qualified source names.
    // All three names resolve to the same synthetic file, but none is safe
    // to forward to the native shell. Never invoke the actual shell here.
    var previousDirectory=Environment.CurrentDirectory;
    try {
      Environment.CurrentDirectory=recycleFixture;
      var driveRelative=Path.GetPathRoot(recyclePresent).Substring(0,2)+"present.bin";
      var rootRelative=recyclePresent.Substring(2);
      Check(File.Exists("present.bin") && File.Exists(driveRelative) && File.Exists(rootRelative),
            "S01 synthetic relative, drive-relative and root-relative paths resolve to fixture");
      nativeCalls=0;
      Check(!FileOps.RecycleWithShell(new[]{"present.bin"},nativeBoundary) && nativeCalls==0,
            "S01 relative recycle source must not reach native shell");
      nativeCalls=0;
      Check(!FileOps.RecycleWithShell(new[]{driveRelative},nativeBoundary) && nativeCalls==0,
            "S01 drive-relative recycle source must not reach native shell");
      nativeCalls=0;
      Check(!FileOps.RecycleWithShell(new[]{rootRelative},nativeBoundary) && nativeCalls==0,
            "S01 root-relative recycle source must not reach native shell");
    } finally { Environment.CurrentDirectory=previousDirectory; }
    // S01: the real request adapter must demand recycle-only and never
    // auto-confirm permanent deletion. Model the native contract without
    // invoking destructive Windows operations on the RED run.
    int policyCalls=0;
    Check(FileOps.RecycleWithNative(new[]{recyclePresent},(nativeItems,nativeFlags)=>{
      policyCalls++;
      return nativeItems.SequenceEqual(new[]{recyclePresent}) && (nativeFlags & 0x00080000u)!=0;
    }) && policyCalls==1, "S01 native request requires explicit recycle-only operation");
    Check(FileOps.RecycleWithNative(new[]{recyclePresent},(nativeItems,nativeFlags)=>(nativeFlags & 0x10u)==0),
          "S01 native request never auto-confirms shell deletion prompts");
    Check(FileOps.RecycleWithNative(new[]{recyclePresent},(nativeItems,nativeFlags)=>(nativeFlags & 0x2000u)!=0),
          "S01 native request excludes connected items not explicitly selected");
    policyCalls=0;
    Check(!FileOps.RecycleWithNative(new[]{recyclePresent},(nativeItems,nativeFlags)=>{policyCalls++;return false;}) &&
          policyCalls==1 && File.Exists(recyclePresent), "S01 refused recycle has no permanent-delete fallback");
    // Callback result controls use opaque non-null sentinel pointers; these
    // are never dereferenced or passed to Windows. Require a created item even
    // for a documented success, and reject ignored/pending/error statuses.
    var callbackItem=new IntPtr(1);
    var callbackCreated=new IntPtr(2);
    Check(new FileOps.RecycleProgressSink().PostDeleteItem(0x80,callbackItem,0x00270008,callbackCreated)==0,
          "S01 callback accepts documented recycle success status with created item");
    Check(new FileOps.RecycleProgressSink().PostDeleteItem(0x80,callbackItem,0x00270008,IntPtr.Zero)<0,
          "S01 callback rejects recycle status without created item");
    Check(new FileOps.RecycleProgressSink().PostDeleteItem(0x80,callbackItem,0x00270005,callbackCreated)<0 &&
          new FileOps.RecycleProgressSink().PostDeleteItem(0x80,callbackItem,0x0027000B,callbackCreated)<0 &&
          new FileOps.RecycleProgressSink().PostDeleteItem(0x80,callbackItem,unchecked((int)0x80004004),callbackCreated)<0,
          "S01 callback rejects ignored pending and failed result even with created pointer");
    // Native integration control: this isolated file may be moved only by the
    // explicit recycle-only adapter. Its success requires the actual Windows
    // PostDeleteItem callback to report a newly created Recycle Bin item.
    var actualRecyclePath=Path.Combine(recycleFixture,"native-recycle-"+Guid.NewGuid().ToString("N")+".bin");
    File.WriteAllBytes(actualRecyclePath,sameBytes);
    var actualRecycleResult=FileOps.Recycle(new[]{actualRecyclePath},message=>Console.WriteLine("INFO native recycle "+message));
    Console.WriteLine("INFO native recycle result="+actualRecycleResult+", fixture remains="+File.Exists(actualRecyclePath));
    Check(actualRecycleResult && !File.Exists(actualRecyclePath),
          "S01 actual Windows shell reports recycled item and removes synthetic source");
    // Verify recovery without enumerating the Recycle Bin or accessing other
    // items. Move only the exact IShellItem received for this synthetic source
    // to a new isolated, empty folder. The receipt stays on its owning STA.
    var restoreFixture=Path.Combine(recycleFixture,"restore-"+Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(restoreFixture);
    var restoreSource=Path.Combine(restoreFixture,"source.bin");
    var restoreDestination=Path.Combine(restoreFixture,"recovered");
    Directory.CreateDirectory(restoreDestination);
    File.WriteAllBytes(restoreSource,sameBytes);
    int restoreReceipts=0;
    bool sourceAbsentAtReceipt=false, nativeRestoreSuccess=false;
    var restoreRecycleResult=FileOps.Recycle(new[]{restoreSource},
      message=>Console.WriteLine("INFO native recovery recycle "+message), receipt=>{
        restoreReceipts++;
        sourceAbsentAtReceipt=!File.Exists(restoreSource);
        if (restoreReceipts!=1 || !sourceAbsentAtReceipt || Directory.EnumerateFileSystemEntries(restoreDestination).Any()) return;
        FileOps.IRecycleFileOperation restoreOperation=null;
        IntPtr restoreFolderItem=IntPtr.Zero, restoreName=IntPtr.Zero;
        try {
          var restoreIid=new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
          int folderStatus=FileOps.SHCreateItemFromParsingName(restoreDestination,IntPtr.Zero,ref restoreIid,out restoreFolderItem);
          Console.WriteLine("INFO native recovery destination hr=0x"+folderStatus.ToString("X8"));
          if (folderStatus!=0 || restoreFolderItem==IntPtr.Zero) return;
          restoreOperation=(FileOps.IRecycleFileOperation)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"),true));
          int restoreFlags=restoreOperation.SetOperationFlags(0x00100000u|0x400u|0x4u|0x2000u);
          Console.WriteLine("INFO native recovery flags hr=0x"+restoreFlags.ToString("X8"));
          if (restoreFlags!=0) return;
          restoreName=Marshal.StringToCoTaskMemUni("source.bin");
          int restoreQueued=restoreOperation.MoveItem(receipt,restoreFolderItem,restoreName,IntPtr.Zero);
          Console.WriteLine("INFO native recovery queue hr=0x"+restoreQueued.ToString("X8"));
          if (restoreQueued!=0) return;
          int restoredStatus=restoreOperation.PerformOperations();
          bool restoreAborted;
          int restoreAbortStatus=restoreOperation.GetAnyOperationsAborted(out restoreAborted);
          Console.WriteLine("INFO native recovery perform hr=0x"+restoredStatus.ToString("X8")+
            ", abort query hr=0x"+restoreAbortStatus.ToString("X8")+", aborted="+restoreAborted);
          nativeRestoreSuccess=restoredStatus==0 && restoreAbortStatus==0 && !restoreAborted;
        } finally {
          if (restoreOperation!=null) Marshal.FinalReleaseComObject(restoreOperation);
          if (restoreFolderItem!=IntPtr.Zero) Marshal.Release(restoreFolderItem);
          if (restoreName!=IntPtr.Zero) Marshal.FreeCoTaskMem(restoreName);
        }
      });
    var recoveredFile=Path.Combine(restoreDestination,"source.bin");
    Check(restoreRecycleResult && restoreReceipts==1 && sourceAbsentAtReceipt,
          "S01 native recovery receives exactly the completed synthetic recycle item");
    Check(nativeRestoreSuccess && !File.Exists(restoreSource) && File.Exists(recoveredFile) &&
          File.ReadAllBytes(recoveredFile).SequenceEqual(sameBytes) &&
          Directory.EnumerateFileSystemEntries(restoreDestination).Count()==1,
          "S01 actual Windows shell recovers exact synthetic file bytes into isolated folder");
    // Verify that substitution is rejected at both path handoffs: before
    // IFileOperation resolves the source and in its PreDeleteItem callback
    // after the item has already been resolved and queued. Each run has a
    // fresh isolated fixture. The diagnostic only schedules the rename.
    foreach (var raceHook in new[]{"SetOperationFlags hr=0x","PreDeleteItem flags=0x"}) {
      var raceFixture=Path.Combine(recycleFixture,"native-race-"+Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(raceFixture);
      var raceOriginal=Path.Combine(raceFixture,"oldest.bin");
      var raceCandidate=Path.Combine(raceFixture,"duplicate.bin");
      var raceParked=Path.Combine(raceFixture,"parked.bin");
      var raceReplacement=Path.Combine(raceFixture,"unrelated.bin");
      File.WriteAllBytes(raceOriginal,sameBytes);
      File.WriteAllBytes(raceCandidate,sameBytes);
      File.WriteAllBytes(raceReplacement,differentBytes);
      File.SetLastWriteTimeUtc(raceOriginal,DateTime.UtcNow.AddDays(-2));
      File.SetLastWriteTimeUtc(raceCandidate,DateTime.UtcNow.AddDays(-1));
      var raceRow=scannedAction(raceOriginal,raceCandidate);
      bool raceAttempted=false,raceParkedCandidate=false,raceSwapped=false;
      var raceRecycleResult=FileOps.RecycleDuplicateNative(raceRow,message=>{
        Console.WriteLine("INFO native duplicate race "+message);
        if (raceAttempted || !message.StartsWith(raceHook,StringComparison.Ordinal)) return;
        raceAttempted=true;
        try {
          File.Move(raceCandidate,raceParked);
          raceParkedCandidate=true;
          File.Move(raceReplacement,raceCandidate);
          raceSwapped=true;
        } catch (IOException ex) {
          Console.WriteLine("INFO native duplicate race rename hr=0x"+ex.HResult.ToString("X8"));
        } catch (UnauthorizedAccessException ex) {
          Console.WriteLine("INFO native duplicate race rename hr=0x"+ex.HResult.ToString("X8"));
        }
      });
      Console.WriteLine("INFO native duplicate race hook="+raceHook+", attempted="+raceAttempted+", parked="+raceParkedCandidate+
        ", substituted="+raceSwapped+", result="+raceRecycleResult+", selected exists="+File.Exists(raceCandidate));
      Check(raceAttempted && (!raceParkedCandidate || raceSwapped),
            "S01 native path race fixture reaches the shell handoff and completes swap if rename is allowed: "+raceHook);
      Check(File.Exists(raceOriginal) && File.ReadAllBytes(raceOriginal).SequenceEqual(sameBytes),
            "S01 path race retains verified original bytes: "+raceHook);
      Check(raceSwapped
            ? !raceRecycleResult && File.Exists(raceCandidate) && File.ReadAllBytes(raceCandidate).SequenceEqual(differentBytes) &&
              File.Exists(raceParked) && File.ReadAllBytes(raceParked).SequenceEqual(sameBytes)
            : !raceParkedCandidate && File.Exists(raceReplacement) && File.ReadAllBytes(raceReplacement).SequenceEqual(differentBytes),
            "S01 native duplicate recycle must never remove unrelated replacement during shell handoff: "+raceHook);
    }
    // Ancestor substitution: replace the directory of an already verified
    // candidate with another ordinary directory or a junction. The unrelated
    // target and retained original are separate, isolated synthetic files.
    foreach (var ancestorHook in new[]{"SetOperationFlags hr=0x","PreDeleteItem flags=0x"})
    foreach (bool ancestorJunction in new[]{false,true}) {
      var ancestorFixture=Path.Combine(recycleFixture,"ancestor-race-"+Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(ancestorFixture);
      var ancestorOriginal=Path.Combine(ancestorFixture,"oldest.bin");
      var ancestorLive=Path.Combine(ancestorFixture,"live");
      var ancestorParked=Path.Combine(ancestorFixture,"parked");
      var ancestorOther=Path.Combine(ancestorFixture,"unrelated");
      Directory.CreateDirectory(ancestorLive); Directory.CreateDirectory(ancestorOther);
      var ancestorCandidate=Path.Combine(ancestorLive,"duplicate.bin");
      var ancestorReplacement=Path.Combine(ancestorOther,"duplicate.bin");
      var ancestorParkedFile=Path.Combine(ancestorParked,"duplicate.bin");
      File.WriteAllBytes(ancestorOriginal,sameBytes);
      File.WriteAllBytes(ancestorCandidate,sameBytes);
      File.WriteAllBytes(ancestorReplacement,differentBytes);
      File.SetLastWriteTimeUtc(ancestorOriginal,DateTime.UtcNow.AddDays(-2));
      File.SetLastWriteTimeUtc(ancestorCandidate,DateTime.UtcNow.AddDays(-1));
      var ancestorRow=scannedAction(ancestorOriginal,ancestorCandidate);
      bool ancestorAttempted=false,ancestorMoved=false,ancestorSwapped=false;
      string ancestorCase=ancestorHook+(ancestorJunction?" junction":" ordinary directory");
      try {
        var ancestorResult=FileOps.RecycleDuplicateNative(ancestorRow,message=>{
          Console.WriteLine("INFO native ancestor race "+message);
          if (ancestorAttempted || !message.StartsWith(ancestorHook,StringComparison.Ordinal)) return;
          ancestorAttempted=true;
          try {
            Directory.Move(ancestorLive,ancestorParked);
            ancestorMoved=true;
            if (ancestorJunction) {
              using (var junctionProcess=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
                "/d /c mklink /J \""+ancestorLive+"\" \""+ancestorOther+"\"") { UseShellExecute=false, CreateNoWindow=true })) {
                junctionProcess.WaitForExit();
                ancestorSwapped=junctionProcess.ExitCode==0 && Directory.Exists(ancestorLive) &&
                  (File.GetAttributes(ancestorLive)&FileAttributes.ReparsePoint)!=0;
              }
            } else {
              Directory.Move(ancestorOther,ancestorLive);
              ancestorSwapped=true;
            }
          } catch (IOException ex) {
            Console.WriteLine("INFO native ancestor race rename hr=0x"+ex.HResult.ToString("X8"));
          } catch (UnauthorizedAccessException ex) {
            Console.WriteLine("INFO native ancestor race rename hr=0x"+ex.HResult.ToString("X8"));
          }
        });
        Console.WriteLine("INFO native ancestor race case="+ancestorCase+", attempted="+ancestorAttempted+
          ", parked="+ancestorMoved+", substituted="+ancestorSwapped+", result="+ancestorResult);
        Check(ancestorAttempted && (!ancestorMoved || ancestorSwapped),
          "S01 ancestor race reaches native handoff and completes substitution if rename allowed: "+ancestorCase);
        Check(File.Exists(ancestorOriginal) && File.ReadAllBytes(ancestorOriginal).SequenceEqual(sameBytes),
          "S01 ancestor race retains verified original bytes: "+ancestorCase);
        var unrelatedCurrent=ancestorSwapped && !ancestorJunction ? ancestorCandidate : ancestorReplacement;
        Check(File.Exists(unrelatedCurrent) && File.ReadAllBytes(unrelatedCurrent).SequenceEqual(differentBytes) &&
          (ancestorSwapped ? !ancestorResult && File.Exists(ancestorParkedFile) &&
            File.ReadAllBytes(ancestorParkedFile).SequenceEqual(sameBytes) : !ancestorMoved),
          "S01 native ancestor substitution never recycles unrelated file: "+ancestorCase);
      } finally {
        // Delete only a created junction itself, never recursively follow it.
        if (Directory.Exists(ancestorLive) && (File.GetAttributes(ancestorLive)&FileAttributes.ReparsePoint)!=0)
          Directory.Delete(ancestorLive,false);
      }
    }
    // Native end-to-end duplicate groups: actual scanner, real bulk selection
    // requests (including the retained row), validated action and Windows
    // recycle-only adapter. Every input is a fresh isolated synthetic file.
    foreach (int nativeGroupSize in new[]{2,3}) {
      var nativeGroupDir=Path.Combine(root,"native-duplicate-group-"+nativeGroupSize);
      Directory.CreateDirectory(nativeGroupDir);
      var nativeGroupFiles=new List<FileInfo>();
      for (int groupIndex=0;groupIndex<nativeGroupSize;groupIndex++) {
        var groupPath=Path.Combine(nativeGroupDir,"copy-"+groupIndex+".bin");
        File.WriteAllBytes(groupPath,sameBytes);
        File.SetLastWriteTimeUtc(groupPath,DateTime.UtcNow.AddDays(-10+groupIndex));
        nativeGroupFiles.Add(new FileInfo(groupPath));
      }
      var nativeGroupRows=FileOps.FindDuplicateRows(nativeGroupFiles,()=>false,(en,ms)=>en);
      foreach (var nativeGroupRow in nativeGroupRows) nativeGroupRow.Sel=true;
      var expectedOriginal=nativeGroupFiles[0].FullName;
      Check(nativeGroupRows.Count==nativeGroupSize &&
            nativeGroupRows.Count(groupItem=>groupItem.IsRetainedCopy && (string)groupItem.Tag==expectedOriginal && !groupItem.Sel)==1 &&
            nativeGroupRows.Count(groupItem=>groupItem.Sel)==nativeGroupSize-1,
            "S01 actual scanned "+nativeGroupSize+"-copy group retains original during bulk request");
      int nativeGroupRecycled=nativeGroupRows.Count(groupItem=>FileOps.RecycleDuplicateNative(groupItem,
            groupMessage=>Console.WriteLine("INFO native duplicate group "+groupMessage)));
      Check(nativeGroupRecycled==nativeGroupSize-1,
            "S01 actual native action recycles only eligible "+nativeGroupSize+"-copy group members");
      Check(File.Exists(expectedOriginal) && File.ReadAllBytes(expectedOriginal).SequenceEqual(sameBytes) &&
            nativeGroupFiles.Skip(1).All(groupFile=>!File.Exists(groupFile.FullName)),
            "S01 actual "+nativeGroupSize+"-copy group leaves exactly original bytes and no duplicate sources");
    }
    // S01 new quarantine slice: no production UI calls this API yet. Use
    // reflection in RED so the new API's absence is a behavioral test failure
    // rather than a compiler error. All paths are isolated synthetic fixtures.
    var quarantineMethod=typeof(FileOps).GetMethod("TryQuarantineDuplicate",
      System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
    Func<ModRow,string,Guid,Action,bool> quarantineMove=(row,vault,id,afterIntent)=>
      quarantineMethod!=null && (bool)quarantineMethod.Invoke(null,new object[]{row,vault,id,afterIntent});
    var quarantineVault=Path.Combine(root,"quarantine-vault"); Directory.CreateDirectory(quarantineVault);
    Func<ModRow> quarantineFixture=()=>{
      var folder=Path.Combine(root,"quarantine-source-"+Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(folder);
      var original=Path.Combine(folder,"original.bin"); var copy=Path.Combine(folder,"copy.bin");
      File.WriteAllBytes(original,sameBytes); File.WriteAllBytes(copy,sameBytes);
      File.SetLastWriteTimeUtc(original,DateTime.UtcNow.AddDays(-2));
      return scannedAction(original,copy);
    };
    var quarantineRow=quarantineFixture(); var quarantineId=Guid.NewGuid();
    var quarantinePath=Path.Combine(quarantineVault,quarantineId.ToString("N")+".bin");
    var quarantineJournal=Path.Combine(quarantineVault,quarantineId.ToString("N")+".json");
    var quarantineSource=(string)quarantineRow.Tag;
    bool intentObserved=false, sourceSwapDenied=false;
    var quarantineResult=quarantineMove(quarantineRow,quarantineVault,quarantineId,()=>{
      // At the actual final move boundary the complete journal must already
      // be readable, the source must still exist and a path swap must fail.
      if(File.Exists(quarantineJournal)) {
        var intent=Json.Read<QuarantineJournalFixture>(File.ReadAllText(quarantineJournal));
        intentObserved=intent!=null && intent.Version==1 && intent.Id==quarantineId.ToString("N") &&
          intent.OriginalPath==quarantineSource && intent.Length==sameBytes.Length && intent.Digest==quarantineRow.DuplicateDigest &&
          intent.VolumeSerial==quarantineRow.DuplicateFileId.VolumeSerial &&
          intent.FileIdLow==quarantineRow.DuplicateFileId.FileIdLow && intent.FileIdHigh==quarantineRow.DuplicateFileId.FileIdHigh &&
          intent.ParentVolumeSerial==intent.VolumeSerial && (intent.ParentIdLow!=0 || intent.ParentIdHigh!=0) &&
          File.Exists(quarantineSource) && !File.Exists(quarantinePath);
      }
      try { File.Move(quarantineSource,quarantineSource+".parked"); }
      catch(IOException) { sourceSwapDenied=true; } catch(UnauthorizedAccessException) { sourceSwapDenied=true; }
    });
    Check(intentObserved && sourceSwapDenied,"S01 quarantine durably records intent before move and denies source path swap on verified handle");
    Console.WriteLine("INFO quarantine actual move result="+quarantineResult+", source exists="+File.Exists(quarantineSource)+
      ", payload exists="+File.Exists(quarantinePath)+", retained exists="+File.Exists(quarantineRow.DuplicateRetainedPath)+
      ", journal exists="+File.Exists(quarantineJournal));
    if(File.Exists(quarantinePath)) {
      FileOps.CacheItem observedQuarantine;
      bool observed=FileOps.TryReadDirectItem(quarantinePath,out observedQuarantine);
      Console.WriteLine("INFO quarantine payload bytes match="+File.ReadAllBytes(quarantinePath).SequenceEqual(sameBytes)+
        ", identity readable="+observed+", identity matches="+(observed &&
          observedQuarantine.Id.VolumeSerial==quarantineRow.DuplicateFileId.VolumeSerial &&
          observedQuarantine.Id.FileIdLow==quarantineRow.DuplicateFileId.FileIdLow &&
          observedQuarantine.Id.FileIdHigh==quarantineRow.DuplicateFileId.FileIdHigh));
    }
    FileOps.CacheItem quarantinedItem;
    Check(quarantineResult && File.Exists(quarantinePath) && !File.Exists(quarantineSource) &&
      File.ReadAllBytes(quarantinePath).SequenceEqual(sameBytes) &&
      FileOps.TryReadDirectItem(quarantinePath,out quarantinedItem) &&
      quarantinedItem.Id.VolumeSerial==quarantineRow.DuplicateFileId.VolumeSerial &&
      quarantinedItem.Id.FileIdLow==quarantineRow.DuplicateFileId.FileIdLow &&
      quarantinedItem.Id.FileIdHigh==quarantineRow.DuplicateFileId.FileIdHigh &&
      File.Exists(quarantineRow.DuplicateRetainedPath) && File.ReadAllBytes(quarantineRow.DuplicateRetainedPath).SequenceEqual(sameBytes),
      "S01 quarantine moves the exact verified file identity, preserving retained original and bytes");
    var quarantineRaceRow=quarantineFixture(); var quarantineRaceId=Guid.NewGuid();
    var quarantineRacePayload=Path.Combine(quarantineVault,quarantineRaceId.ToString("N")+".bin");
    var quarantineRaceIntent=Path.Combine(quarantineVault,quarantineRaceId.ToString("N")+".json");
    bool quarantineRaceInjected=false;
    var quarantineRaceResult=quarantineMove(quarantineRaceRow,quarantineVault,quarantineRaceId,()=>{
      File.WriteAllBytes(quarantineRacePayload,differentBytes); quarantineRaceInjected=true;
    });
    Check(quarantineRaceInjected && !quarantineRaceResult && File.Exists(quarantineRaceIntent) &&
      File.ReadAllBytes(quarantineRacePayload).SequenceEqual(differentBytes) &&
      File.ReadAllBytes((string)quarantineRaceRow.Tag).SequenceEqual(sameBytes),
      "S01 quarantine refuses a late destination collision without overwriting or losing either file");
    var journalCollisionRow=quarantineFixture(); var journalCollisionId=Guid.NewGuid();
    var journalCollisionPath=Path.Combine(quarantineVault,journalCollisionId.ToString("N")+".json");
    File.WriteAllText(journalCollisionPath,"existing journal fixture");
    Check(!quarantineMove(journalCollisionRow,quarantineVault,journalCollisionId,null) &&
      File.ReadAllText(journalCollisionPath)=="existing journal fixture" &&
      !File.Exists(Path.Combine(quarantineVault,journalCollisionId.ToString("N")+".bin")) &&
      File.ReadAllBytes((string)journalCollisionRow.Tag).SequenceEqual(sameBytes),
      "S01 quarantine refuses existing journal without overwriting or moving the source");
    var changedQuarantineRow=quarantineFixture(); var changedQuarantineId=Guid.NewGuid();
    File.WriteAllBytes((string)changedQuarantineRow.Tag,differentBytes);
    Check(!quarantineMove(changedQuarantineRow,quarantineVault,changedQuarantineId,null) &&
      File.ReadAllBytes((string)changedQuarantineRow.Tag).SequenceEqual(differentBytes) &&
      !File.Exists(Path.Combine(quarantineVault,changedQuarantineId.ToString("N")+".json")),
      "S01 quarantine refuses same-size changed candidate before writing recovery intent");
    var lockedQuarantineRow=quarantineFixture(); var lockedQuarantineId=Guid.NewGuid();
    using(var lockQuarantine=new FileStream((string)lockedQuarantineRow.Tag,FileMode.Open,FileAccess.Read,FileShare.None)) {
      Check(!quarantineMove(lockedQuarantineRow,quarantineVault,lockedQuarantineId,null) &&
        !File.Exists(Path.Combine(quarantineVault,lockedQuarantineId.ToString("N")+".json")),
        "S01 quarantine refuses locked candidate before writing recovery intent");
    }
    // S01 restore: reconstruct from durable journal, not in-memory scan rows.
    var restoreQuarantineMethod=typeof(FileOps).GetMethod("TryRestoreQuarantinedDuplicate",
      System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
    Func<string,Guid,string,Action,bool> restoreQuarantine=(vault,id,scope,beforeRename)=>
      restoreQuarantineMethod!=null && (bool)restoreQuarantineMethod.Invoke(null,new object[]{vault,id,scope,beforeRename});
    FileOps.CacheItem restoredQuarantineItem;
    Check(restoreQuarantine(quarantineVault,quarantineId,root,null) &&
      !File.Exists(quarantinePath) && File.Exists(quarantineJournal) &&
      File.Exists(quarantineSource) && File.ReadAllBytes(quarantineSource).SequenceEqual(sameBytes) &&
      FileOps.TryReadDirectItem(quarantineSource,out restoredQuarantineItem) &&
      restoredQuarantineItem.Id.VolumeSerial==quarantineRow.DuplicateFileId.VolumeSerial &&
      restoredQuarantineItem.Id.FileIdLow==quarantineRow.DuplicateFileId.FileIdLow &&
      restoredQuarantineItem.Id.FileIdHigh==quarantineRow.DuplicateFileId.FileIdHigh &&
      File.ReadAllBytes(quarantineRow.DuplicateRetainedPath).SequenceEqual(sameBytes),
      "S01 quarantine restore reconstructs from journal and restores exact identity without consuming recovery record");
    var restoreRaceRow=quarantineFixture(); var restoreRaceId=Guid.NewGuid();
    var restoreRaceSource=(string)restoreRaceRow.Tag;
    var restoreRacePayload=Path.Combine(quarantineVault,restoreRaceId.ToString("N")+".bin");
    var restoreRaceJournal=Path.Combine(quarantineVault,restoreRaceId.ToString("N")+".json");
    Check(quarantineMove(restoreRaceRow,quarantineVault,restoreRaceId,null),"S01 actual quarantine restore collision fixture prepared");
    bool restoreLateInjected=false;
    var restoreRaceResult=restoreQuarantine(quarantineVault,restoreRaceId,root,()=>{
      File.WriteAllBytes(restoreRaceSource,differentBytes); restoreLateInjected=true;
    });
    Check(restoreLateInjected && !restoreRaceResult && File.Exists(restoreRaceJournal) &&
      File.ReadAllBytes(restoreRaceSource).SequenceEqual(differentBytes) &&
      File.ReadAllBytes(restoreRacePayload).SequenceEqual(sameBytes),
      "S01 quarantine restore refuses late original-path collision without losing either file");
    // Retry once the synthetic conflicting file is moved aside.
    if(!File.Exists(restoreRaceSource)) File.WriteAllBytes(restoreRaceSource,differentBytes);
    var restoreRaceParked=restoreRaceSource+".conflict";
    File.Move(restoreRaceSource,restoreRaceParked);
    Check(restoreQuarantine(quarantineVault,restoreRaceId,root,null) &&
      File.Exists(restoreRaceJournal) && !File.Exists(restoreRacePayload) &&
      File.ReadAllBytes(restoreRaceSource).SequenceEqual(sameBytes) &&
      File.ReadAllBytes(restoreRaceParked).SequenceEqual(differentBytes),
      "S01 quarantine restore retries same journal after conflict is resolved");
    var restoreParentRow=quarantineFixture(); var restoreParentId=Guid.NewGuid();
    var restoreParentSource=(string)restoreParentRow.Tag;
    var restoreParentPayload=Path.Combine(quarantineVault,restoreParentId.ToString("N")+".bin");
    Check(quarantineMove(restoreParentRow,quarantineVault,restoreParentId,null),"S01 restore replaced-parent fixture prepared");
    var restoreOriginalParent=Path.GetDirectoryName(restoreParentSource);
    Directory.Move(restoreOriginalParent,restoreOriginalParent+".parked"); Directory.CreateDirectory(restoreOriginalParent);
    Check(!restoreQuarantine(quarantineVault,restoreParentId,root,null) && !File.Exists(restoreParentSource) &&
      File.ReadAllBytes(restoreParentPayload).SequenceEqual(sameBytes),
      "S01 quarantine restore refuses replaced original parent identity");
    var restoreChangedRow=quarantineFixture(); var restoreChangedId=Guid.NewGuid();
    var restoreChangedPayload=Path.Combine(quarantineVault,restoreChangedId.ToString("N")+".bin");
    Check(quarantineMove(restoreChangedRow,quarantineVault,restoreChangedId,null),"S01 restore changed-payload fixture prepared");
    File.WriteAllBytes(restoreChangedPayload,differentBytes);
    Check(!restoreQuarantine(quarantineVault,restoreChangedId,root,null) &&
      !File.Exists((string)restoreChangedRow.Tag) && File.ReadAllBytes(restoreChangedPayload).SequenceEqual(differentBytes),
      "S01 quarantine restore refuses changed payload content at equal size");
    var restoreSwappedRow=quarantineFixture(); var restoreSwappedId=Guid.NewGuid();
    var restoreSwappedPayload=Path.Combine(quarantineVault,restoreSwappedId.ToString("N")+".bin");
    Check(quarantineMove(restoreSwappedRow,quarantineVault,restoreSwappedId,null),"S01 restore substituted-payload fixture prepared");
    File.Move(restoreSwappedPayload,restoreSwappedPayload+".parked"); File.WriteAllBytes(restoreSwappedPayload,sameBytes);
    Check(!restoreQuarantine(quarantineVault,restoreSwappedId,root,null) &&
      !File.Exists((string)restoreSwappedRow.Tag) && File.Exists(restoreSwappedPayload+".parked") &&
      File.ReadAllBytes(restoreSwappedPayload).SequenceEqual(sameBytes),
      "S01 quarantine restore refuses same-bytes replacement payload identity");
    var restoreScopeRow=quarantineFixture(); var restoreScopeId=Guid.NewGuid();
    var restoreScopePayload=Path.Combine(quarantineVault,restoreScopeId.ToString("N")+".bin");
    var restoreScopeJournal=Path.Combine(quarantineVault,restoreScopeId.ToString("N")+".json");
    Check(quarantineMove(restoreScopeRow,quarantineVault,restoreScopeId,null),"S01 restore scope/journal fixture prepared");
    var differentRestoreScope=Path.Combine(root,"other-scope"); Directory.CreateDirectory(differentRestoreScope);
    Check(!restoreQuarantine(quarantineVault,restoreScopeId,differentRestoreScope,null) &&
      !File.Exists((string)restoreScopeRow.Tag) && File.Exists(restoreScopePayload),
      "S01 quarantine restore refuses original path outside trusted scope");
    File.WriteAllText(restoreScopeJournal,"{ incomplete journal");
    Check(!restoreQuarantine(quarantineVault,restoreScopeId,root,null) &&
      !File.Exists((string)restoreScopeRow.Tag) && File.ReadAllBytes(restoreScopePayload).SequenceEqual(sameBytes),
      "S01 quarantine restore preserves payload when recovery journal is malformed");
    // S01 read-only reconciliation from actual durable records. In particular
    // never claim an interrupted intent meant the move completed.
    var inspectQuarantineMethod=typeof(FileOps).GetMethod("InspectQuarantine",
      System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
    Func<Func<bool>,int,object> inspectQuarantine=(cancel,budget)=>inspectQuarantineMethod==null?null:
      inspectQuarantineMethod.Invoke(null,new object[]{quarantineVault,root,cancel,budget});
    Func<object,bool> reconciliationComplete=scan=>scan!=null && (bool)scan.GetType().GetProperty("Complete").GetValue(scan,null);
    Func<object,Guid,string> reconciliationState=(scan,id)=>{
      if(scan==null) return "";
      var list=(System.Collections.IEnumerable)scan.GetType().GetProperty("Records").GetValue(scan,null);
      foreach(var record in list)
        if((Guid)record.GetType().GetProperty("Id").GetValue(record,null)==id)
          return record.GetType().GetProperty("State").GetValue(record,null).ToString();
      return "";
    };
    var reconcileReadyRow=quarantineFixture(); var reconcileReadyId=Guid.NewGuid();
    Check(quarantineMove(reconcileReadyRow,quarantineVault,reconcileReadyId,null),"S01 reconciliation recoverable fixture prepared");
    var reconcileOccupiedRow=quarantineFixture(); var reconcileOccupiedId=Guid.NewGuid();
    Check(quarantineMove(reconcileOccupiedRow,quarantineVault,reconcileOccupiedId,null),"S01 reconciliation occupied fixture prepared");
    File.WriteAllBytes((string)reconcileOccupiedRow.Tag,differentBytes);
    var reconcileInterruptedRow=quarantineFixture(); var reconcileInterruptedId=Guid.NewGuid();
    var reconcileInterruptedJournal=Path.Combine(quarantineVault,reconcileInterruptedId.ToString("N")+".json");
    Check(!quarantineMove(reconcileInterruptedRow,quarantineVault,reconcileInterruptedId,()=>{throw new IOException("synthetic interruption before move");}) &&
      File.Exists(reconcileInterruptedJournal) && File.Exists((string)reconcileInterruptedRow.Tag),
      "S01 reconciliation interrupted intent fixture retains exact source and journal");
    var reconcileMissingRow=quarantineFixture(); var reconcileMissingId=Guid.NewGuid();
    Check(quarantineMove(reconcileMissingRow,quarantineVault,reconcileMissingId,null),"S01 reconciliation missing fixture prepared");
    File.Delete(Path.Combine(quarantineVault,reconcileMissingId.ToString("N")+".bin"));
    var reconcileOrphanId=Guid.NewGuid();
    var reconcileOrphanPath=Path.Combine(quarantineVault,reconcileOrphanId.ToString("N")+".bin");
    File.WriteAllBytes(reconcileOrphanPath,sameBytes);
    var reconcileScan=inspectQuarantine(()=>false,300);
    Check(reconciliationComplete(reconcileScan) &&
      reconciliationState(reconcileScan,reconcileReadyId)=="Recoverable" &&
      reconciliationState(reconcileScan,reconcileOccupiedId)=="OriginalOccupied",
      "S01 reconciliation distinguishes verified recoverable payload from occupied original path");
    Check(reconciliationComplete(reconcileScan) &&
      reconciliationState(reconcileScan,quarantineId)=="AtOriginal" &&
      reconciliationState(reconcileScan,restoreRaceId)=="AtOriginal" &&
      reconciliationState(reconcileScan,reconcileInterruptedId)=="AtOriginal",
      "S01 reconciliation treats restored and interrupted-before-move records as at original, not proven restoration");
    Check(reconciliationComplete(reconcileScan) &&
      reconciliationState(reconcileScan,restoreParentId)=="OriginalParentUnavailable" &&
      reconciliationState(reconcileScan,restoreChangedId)=="PayloadConflict" &&
      reconciliationState(reconcileScan,restoreSwappedId)=="PayloadConflict" &&
      reconciliationState(reconcileScan,quarantineRaceId)=="PayloadConflict",
      "S01 reconciliation distinguishes unavailable parent and changed or substituted payloads");
    Check(reconciliationComplete(reconcileScan) &&
      reconciliationState(reconcileScan,restoreScopeId)=="InvalidJournal" &&
      reconciliationState(reconcileScan,reconcileMissingId)=="MissingOrUnknown" &&
      reconciliationState(reconcileScan,reconcileOrphanId)=="OrphanPayload",
      "S01 reconciliation distinguishes malformed journal, missing payload and orphan bytes");
    var reconcileCancelled=inspectQuarantine(()=>true,300);
    var reconcileLimited=inspectQuarantine(()=>false,1);
    Check(reconcileCancelled!=null && !reconciliationComplete(reconcileCancelled) &&
      reconcileLimited!=null && !reconciliationComplete(reconcileLimited) &&
      reconciliationState(reconcileLimited,reconcileReadyId)=="" &&
      reconciliationState(reconcileCancelled,reconcileReadyId)=="",
      "S01 reconciliation marks cancelled or budget-limited scan incomplete without actionable records");
    Check(File.Exists(reconcileInterruptedJournal) && File.Exists(reconcileOrphanPath) &&
      File.ReadAllBytes(reconcileOrphanPath).SequenceEqual(sameBytes) &&
      File.ReadAllBytes((string)reconcileOccupiedRow.Tag).SequenceEqual(differentBytes) &&
      File.Exists(Path.Combine(quarantineVault,reconcileReadyId.ToString("N")+".bin")),
      "S01 reconciliation never deletes or alters recovery records or payloads");
    // Reserved vault creation is a separate gate from native move/restore.
    // Every profile scope below is synthetic, never Environment.UserProfile.
    var vaultMethod=typeof(FileOps).GetMethod("WithUserRecoveryVault",
      System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
    Func<string,bool,Func<string,bool>,bool> useVault=(scope,create,work)=>
      vaultMethod!=null && (bool)vaultMethod.Invoke(null,new object[]{scope,create,work});
    var safeProfile=Path.Combine(root,"recovery-profile"); Directory.CreateDirectory(safeProfile);
    var safeVault=Path.Combine(safeProfile,".KEMAS-Recovery");
    var safeMarker=Path.Combine(safeVault,".kemas-vault-v1");
    bool vaultCalled=false;
    Check(!useVault(safeProfile,false,v=>{vaultCalled=true;return true;}) &&
      !vaultCalled && !Directory.Exists(safeVault),
      "S01 missing vault read-only validation never creates storage");
    Check(useVault(safeProfile,true,v=>{vaultCalled=StringComparer.OrdinalIgnoreCase.Equals(v,safeVault);return vaultCalled;}) &&
      vaultCalled && Directory.Exists(safeVault) && File.Exists(safeMarker),
      "S01 explicitly create reserved same-volume profile vault and durable marker");
    byte[] safeMarkerBytes=File.Exists(safeMarker)?File.ReadAllBytes(safeMarker):new byte[]{1,2,3};
    bool markerWriteDenied=false, vaultRenameDenied=false;
    Check(useVault(safeProfile,false,v=>{
      try { using(var f=new FileStream(safeMarker,FileMode.Open,FileAccess.Write,FileShare.Read)){} }
      catch(IOException){markerWriteDenied=true;} catch(UnauthorizedAccessException){markerWriteDenied=true;}
      try { Directory.Move(v,v+".parked"); }
      catch(IOException){vaultRenameDenied=true;} catch(UnauthorizedAccessException){vaultRenameDenied=true;}
      return true;
    }) && markerWriteDenied && vaultRenameDenied && File.Exists(safeMarker) &&
      File.ReadAllBytes(safeMarker).SequenceEqual(safeMarkerBytes),
      "S01 existing vault marker and directory stay pinned throughout authorized work");
    var occupiedProfile=Path.Combine(root,"recovery-occupied-profile");
    var occupiedVault=Path.Combine(occupiedProfile,".KEMAS-Recovery");
    Directory.CreateDirectory(occupiedVault);
    var occupiedVaultFile=Path.Combine(occupiedVault,"keep.txt"); File.WriteAllText(occupiedVaultFile,"synthetic");
    Check(!useVault(occupiedProfile,true,v=>true) && !File.Exists(Path.Combine(occupiedVault,".kemas-vault-v1")) &&
      File.ReadAllText(occupiedVaultFile)=="synthetic",
      "S01 refuses pre-existing unmarked reserved folder without adopting or modifying it");
    var copiedMarkerProfile=Path.Combine(root,"recovery-copied-marker");
    var copiedMarkerVault=Path.Combine(copiedMarkerProfile,".KEMAS-Recovery");
    Directory.CreateDirectory(copiedMarkerVault);
    File.WriteAllBytes(Path.Combine(copiedMarkerVault,".kemas-vault-v1"),safeMarkerBytes);
    Check(!useVault(copiedMarkerProfile,true,v=>true),
      "S01 marker copied to a different profile and vault identity is refused");
    if(File.Exists(safeMarker)) File.WriteAllText(safeMarker,"invalid marker");
    Check(!useVault(safeProfile,true,v=>true) && (!File.Exists(safeMarker)||File.ReadAllText(safeMarker)=="invalid marker"),
      "S01 corrupted existing marker is rejected without overwrite or adoption");
    var junctionProfile=Path.Combine(root,"recovery-junction-profile"); Directory.CreateDirectory(junctionProfile);
    var junctionVault=Path.Combine(junctionProfile,".KEMAS-Recovery");
    var junctionVaultTarget=Path.Combine(root,"recovery-junction-target"); Directory.CreateDirectory(junctionVaultTarget);
    var junctionVaultMarker=Path.Combine(junctionVaultTarget,"sentinel.txt"); File.WriteAllText(junctionVaultMarker,"untouched");
    try {
      using(var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
        "/d /c mklink /J \""+junctionVault+"\" \""+junctionVaultTarget+"\"") {UseShellExecute=false,CreateNoWindow=true})) {
        proc.WaitForExit();
        Check(proc.ExitCode==0 && Directory.Exists(junctionVault) &&
          (File.GetAttributes(junctionVault)&FileAttributes.ReparsePoint)!=0,"S01 synthetic recovery vault junction fixture created");
      }
      Check(!useVault(junctionProfile,true,v=>true) && !File.Exists(Path.Combine(junctionVaultTarget,".kemas-vault-v1")) &&
        File.ReadAllText(junctionVaultMarker)=="untouched","S01 redirected vault is refused without writing target");
    } finally {
      if(Directory.Exists(junctionVault) && (File.GetAttributes(junctionVault)&FileAttributes.ReparsePoint)!=0) Directory.Delete(junctionVault,false);
    }
    var redirectedProfile=Path.Combine(root,"recovery-redirected-profile");
    try {
      using(var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
        "/d /c mklink /J \""+redirectedProfile+"\" \""+junctionVaultTarget+"\"") {UseShellExecute=false,CreateNoWindow=true})) {
        proc.WaitForExit();
        Check(proc.ExitCode==0 && Directory.Exists(redirectedProfile) &&
          (File.GetAttributes(redirectedProfile)&FileAttributes.ReparsePoint)!=0,"S01 synthetic recovery scope junction fixture created");
      }
      Check(!useVault(redirectedProfile,true,v=>true) && !Directory.Exists(Path.Combine(junctionVaultTarget,".KEMAS-Recovery")),
        "S01 redirected profile scope cannot create recovery vault in target");
    } finally {
      if(Directory.Exists(redirectedProfile) && (File.GetAttributes(redirectedProfile)&FileAttributes.ReparsePoint)!=0) Directory.Delete(redirectedProfile,false);
    }
    // Production recovery entry points must never trust an arbitrary vault,
    // adopt an unmarked path, or create storage when merely inspecting.
    var userInspectMethod=typeof(FileOps).GetMethod("InspectUserQuarantine",
      System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
    var userRestoreMethod=typeof(FileOps).GetMethod("TryRestoreUserQuarantine",
      System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
    Func<string,Func<bool>,int,FileOps.QuarantineInspection> userInspect=(scope,cancel,budget)=>
      userInspectMethod==null?null:(FileOps.QuarantineInspection)userInspectMethod.Invoke(null,new object[]{scope,cancel,budget});
    Func<string,Guid,bool> userRestore=(scope,id)=>userRestoreMethod!=null &&
      (bool)userRestoreMethod.Invoke(null,new object[]{scope,id});
    var wrappedProfile=Path.Combine(root,"recovery-wrapped-profile"); Directory.CreateDirectory(wrappedProfile);
    var wrappedVault=Path.Combine(wrappedProfile,".KEMAS-Recovery");
    var absentInspection=userInspect(wrappedProfile,()=>false,100);
    Check(absentInspection!=null && absentInspection.Complete && absentInspection.Records.Count==0 &&
      !Directory.Exists(wrappedVault),"S01 user recovery inventory recognizes absent vault without creating it");
    Check(useVault(wrappedProfile,true,v=>true),"S01 prepared synthetic validated user vault");
    var markerInspection=userInspect(wrappedProfile,()=>false,100);
    Check(markerInspection!=null && markerInspection.Complete && markerInspection.Records.Count==0 &&
      markerInspection.UnrecognizedEntries==0,"S01 validated vault marker is not reported as unknown recovery entry");
    var wrappedKeep=Path.Combine(wrappedProfile,"keep.bin"); File.WriteAllBytes(wrappedKeep,sameBytes);
    var wrappedCopy=Path.Combine(wrappedProfile,"copy.bin"); File.WriteAllBytes(wrappedCopy,sameBytes);
    File.SetLastWriteTimeUtc(wrappedKeep,DateTime.UtcNow.AddDays(-2));
    var wrappedRows=FileOps.FindDuplicateRows(new[]{new FileInfo(wrappedKeep),new FileInfo(wrappedCopy)},()=>false,(en,ms)=>en);
    var wrappedRow=wrappedRows.First(wrappedCandidate=>wrappedCandidate.CanSelect); wrappedRow.Sel=true; var wrappedId=Guid.NewGuid();
    Check(useVault(wrappedProfile,false,v=>FileOps.TryQuarantineDuplicate(wrappedRow,v,wrappedId)) &&
      File.Exists(wrappedKeep) && !File.Exists(wrappedCopy),"S01 prepared real quarantine in validated synthetic user vault");
    var extraEntry=Path.Combine(wrappedVault,"unknown.txt"); File.WriteAllText(extraEntry,"keep");
    var wrappedInspection=userInspect(wrappedProfile,()=>false,100);
    Check(wrappedInspection!=null && wrappedInspection.Complete && wrappedInspection.UnrecognizedEntries==1 &&
      wrappedInspection.Records.Count==1 && wrappedInspection.Records[0].Id==wrappedId &&
      wrappedInspection.Records[0].State==FileOps.QuarantineState.Recoverable &&
      wrappedInspection.Records[0].OriginalPath==wrappedCopy && File.ReadAllText(extraEntry)=="keep",
      "S01 validated user recovery inventory finds recoverable payload and preserves unrecognized entry");
    var wrappedCancelled=userInspect(wrappedProfile,()=>true,100);
    var wrappedLimited=userInspect(wrappedProfile,()=>false,1);
    Check(wrappedCancelled!=null && !wrappedCancelled.Complete && wrappedCancelled.Records.Count==0 &&
      wrappedLimited!=null && !wrappedLimited.Complete && wrappedLimited.Records.Count==0,
      "S01 user inventory cancellation and budget failures give no actionable records");
    File.WriteAllText(wrappedCopy,"occupied");
    Check(!userRestore(wrappedProfile,wrappedId) && File.ReadAllText(wrappedCopy)=="occupied" &&
      File.Exists(Path.Combine(wrappedVault,wrappedId.ToString("N")+".bin")),
      "S01 user restore refuses occupied original path and keeps recovery payload");
    File.Delete(wrappedCopy);
    var wrappedMarker=Path.Combine(wrappedVault,".kemas-vault-v1");
    var wrappedMarkerBytes=File.ReadAllBytes(wrappedMarker);
    File.WriteAllText(wrappedMarker,"corrupt");
    var invalidInspection=userInspect(wrappedProfile,()=>false,100);
    Check(invalidInspection!=null && !invalidInspection.Complete && invalidInspection.Records.Count==0 &&
      !userRestore(wrappedProfile,wrappedId) && !File.Exists(wrappedCopy) &&
      File.Exists(Path.Combine(wrappedVault,wrappedId.ToString("N")+".bin")) &&
      File.ReadAllText(wrappedMarker)=="corrupt","S01 user inventory and restore refuse damaged vault marker without writing");
    File.WriteAllBytes(wrappedMarker,wrappedMarkerBytes);
    Check(userRestore(wrappedProfile,wrappedId) && File.Exists(wrappedCopy) &&
      File.ReadAllBytes(wrappedCopy).SequenceEqual(sameBytes) && File.ReadAllBytes(wrappedKeep).SequenceEqual(sameBytes) &&
      !File.Exists(Path.Combine(wrappedVault,wrappedId.ToString("N")+".bin")) &&
      File.Exists(Path.Combine(wrappedVault,wrappedId.ToString("N")+".json")),
      "S01 user restore returns verified payload to original path and keeps journal");
    // Final production move boundary: only an explicitly selected in-profile
    // candidate and retained copy may authorize creation of the reserved vault.
    var userMoveMethod=typeof(FileOps).GetMethod("TryMoveUserDuplicate",
      System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
    Func<string,ModRow,Guid,bool> userMove=(scope,moveRow,id)=>userMoveMethod!=null &&
      (bool)userMoveMethod.Invoke(null,new object[]{scope,moveRow,id});
    var userMoveProfile=Path.Combine(root,"user-move-pair"); Directory.CreateDirectory(userMoveProfile);
    var userMoveKeep=Path.Combine(userMoveProfile,"keep.bin"); File.WriteAllBytes(userMoveKeep,sameBytes);
    var userMoveCopy=Path.Combine(userMoveProfile,"copy.bin"); File.WriteAllBytes(userMoveCopy,sameBytes);
    File.SetLastWriteTimeUtc(userMoveKeep,DateTime.UtcNow.AddDays(-2));
    var userMoveRows=FileOps.FindDuplicateRows(new[]{new FileInfo(userMoveKeep),new FileInfo(userMoveCopy)},()=>false,(en,ms)=>en);
    var userMoveOriginal=userMoveRows.Single(moveOriginal=>moveOriginal.IsRetainedCopy);
    var userMoveCandidate=userMoveRows.Single(moveCandidate=>moveCandidate.CanSelect);
    var userMoveVault=Path.Combine(userMoveProfile,".KEMAS-Recovery");
    userMoveOriginal.Sel=true;
    Check(!userMove(userMoveProfile,userMoveOriginal,Guid.NewGuid()) &&
      !userMove(userMoveProfile,userMoveCandidate,Guid.NewGuid()) && !Directory.Exists(userMoveVault) &&
      File.Exists(userMoveKeep) && File.Exists(userMoveCopy),
      "S01 profile move refuses retained and unselected copies without creating vault");
    userMoveCandidate.Sel=true;
    Check(!userMove(userMoveProfile,userMoveCandidate,Guid.Empty) && !Directory.Exists(userMoveVault),
      "S01 invalid recovery id cannot create vault");
    var userMoveId=Guid.NewGuid();
    bool userMoveDone=userMove(userMoveProfile,userMoveCandidate,userMoveId);
    Check(userMoveDone && File.ReadAllBytes(userMoveKeep).SequenceEqual(sameBytes) && !File.Exists(userMoveCopy) &&
      File.Exists(Path.Combine(userMoveVault,".kemas-vault-v1")) &&
      File.ReadAllBytes(Path.Combine(userMoveVault,userMoveId.ToString("N")+".bin")).SequenceEqual(sameBytes) &&
      File.Exists(Path.Combine(userMoveVault,userMoveId.ToString("N")+".json")),
      "S01 production profile move quarantines selected two-copy candidate and preserves retained original");
    Check(userMoveDone && userRestore(userMoveProfile,userMoveId) && File.ReadAllBytes(userMoveCopy).SequenceEqual(sameBytes) &&
      File.ReadAllBytes(userMoveKeep).SequenceEqual(sameBytes),
      "S01 production profile move is reversibly restored by validated journal");
    var userMoveThree=Path.Combine(root,"user-move-three"); Directory.CreateDirectory(userMoveThree);
    var userThreeKeep=Path.Combine(userMoveThree,"keep.bin"); File.WriteAllBytes(userThreeKeep,sameBytes);
    var userThreeA=Path.Combine(userMoveThree,"a.bin"); File.WriteAllBytes(userThreeA,sameBytes);
    var userThreeB=Path.Combine(userMoveThree,"b.bin"); File.WriteAllBytes(userThreeB,sameBytes);
    File.SetLastWriteTimeUtc(userThreeKeep,DateTime.UtcNow.AddDays(-2));
    var userThreeRows=FileOps.FindDuplicateRows(new[]{new FileInfo(userThreeKeep),new FileInfo(userThreeA),new FileInfo(userThreeB)},()=>false,(en,ms)=>en);
    int userThreeMoved=0;
    foreach(var moveThreeRow in userThreeRows) { moveThreeRow.Sel=true; if(userMove(userMoveThree,moveThreeRow,Guid.NewGuid())) userThreeMoved++; }
    var userThreeInventory=userInspect(userMoveThree,()=>false,100);
    Check(userThreeMoved==2 && File.Exists(userThreeKeep) && !File.Exists(userThreeA) && !File.Exists(userThreeB) &&
      File.ReadAllBytes(userThreeKeep).SequenceEqual(sameBytes) && userThreeInventory!=null &&
      userThreeInventory.Complete && userThreeInventory.Records.Count==2 &&
      userThreeInventory.Records.All(moveRecord=>moveRecord.State==FileOps.QuarantineState.Recoverable),
      "S01 production profile move of all requested three-copy rows preserves oldest and journals two recoverable copies");
    var userScope=Path.Combine(root,"user-move-scope"); Directory.CreateDirectory(userScope);
    var userScopeSibling=userScope+"-sibling"; Directory.CreateDirectory(userScopeSibling);
    var userScopeInside=Path.Combine(userScope,"inside.bin"); File.WriteAllBytes(userScopeInside,sameBytes);
    var userScopeOutside=Path.Combine(userScopeSibling,"outside.bin"); File.WriteAllBytes(userScopeOutside,sameBytes);
    File.SetLastWriteTimeUtc(userScopeInside,DateTime.UtcNow.AddDays(-3));
    var userScopeRows=FileOps.FindDuplicateRows(new[]{new FileInfo(userScopeInside),new FileInfo(userScopeOutside)},()=>false,(en,ms)=>en);
    var userScopeCandidate=userScopeRows.Single(scopeCandidate=>scopeCandidate.CanSelect); userScopeCandidate.Sel=true;
    Check(!userMove(userScope,userScopeCandidate,Guid.NewGuid()) &&
      !userMove(userScopeSibling,userScopeCandidate,Guid.NewGuid()) && File.Exists(userScopeInside) && File.Exists(userScopeOutside) &&
      !Directory.Exists(Path.Combine(userScope,".KEMAS-Recovery")) && !Directory.Exists(Path.Combine(userScopeSibling,".KEMAS-Recovery")),
      "S01 production move refuses candidate or retained outside exact selected profile before creating vault");
    var userScopeApp=Path.Combine(userScope,"AppData"); Directory.CreateDirectory(userScopeApp);
    var userScopeAppFile=Path.Combine(userScopeApp,"keep.bin"); File.WriteAllBytes(userScopeAppFile,sameBytes);
    File.SetLastWriteTimeUtc(userScopeAppFile,DateTime.UtcNow.AddDays(-5));
    var userAppRows=FileOps.FindDuplicateRows(new[]{new FileInfo(userScopeInside),new FileInfo(userScopeAppFile)},()=>false,(en,ms)=>en);
    var userAppCandidate=userAppRows.Single(appCandidate=>appCandidate.CanSelect); userAppCandidate.Sel=true;
    Check(!userMove(userScope,userAppCandidate,Guid.NewGuid()) && File.Exists(userScopeAppFile) && File.Exists(userScopeInside) &&
      !Directory.Exists(Path.Combine(userScope,".KEMAS-Recovery")),
      "S01 production move excludes AppData even with explicit manipulated duplicate snapshot");
    var userStaleProfile=Path.Combine(root,"user-move-stale"); Directory.CreateDirectory(userStaleProfile);
    var userStaleKeep=Path.Combine(userStaleProfile,"keep.bin"); File.WriteAllBytes(userStaleKeep,sameBytes);
    var userStaleCopy=Path.Combine(userStaleProfile,"copy.bin"); File.WriteAllBytes(userStaleCopy,sameBytes);
    File.SetLastWriteTimeUtc(userStaleKeep,DateTime.UtcNow.AddDays(-2));
    var userStaleRows=FileOps.FindDuplicateRows(new[]{new FileInfo(userStaleKeep),new FileInfo(userStaleCopy)},()=>false,(en,ms)=>en);
    var userStaleCandidate=userStaleRows.Single(staleCandidate=>staleCandidate.CanSelect); userStaleCandidate.Sel=true;
    File.WriteAllBytes(userStaleCopy,differentBytes);
    Check(!userMove(userStaleProfile,userStaleCandidate,Guid.NewGuid()) &&
      File.ReadAllBytes(userStaleKeep).SequenceEqual(sameBytes) && File.ReadAllBytes(userStaleCopy).SequenceEqual(differentBytes),
      "S01 production move refuses equal-size changed content and preserves both files");
    var userOccupiedProfile=Path.Combine(root,"user-move-occupied"); Directory.CreateDirectory(userOccupiedProfile);
    var userOccupiedVault=Path.Combine(userOccupiedProfile,".KEMAS-Recovery"); Directory.CreateDirectory(userOccupiedVault);
    var userOccupiedSentinel=Path.Combine(userOccupiedVault,"sentinel.txt"); File.WriteAllText(userOccupiedSentinel,"keep");
    var userOccupiedKeep=Path.Combine(userOccupiedProfile,"keep.bin"); File.WriteAllBytes(userOccupiedKeep,sameBytes);
    var userOccupiedCopy=Path.Combine(userOccupiedProfile,"copy.bin"); File.WriteAllBytes(userOccupiedCopy,sameBytes);
    File.SetLastWriteTimeUtc(userOccupiedKeep,DateTime.UtcNow.AddDays(-2));
    var userOccupiedRows=FileOps.FindDuplicateRows(new[]{new FileInfo(userOccupiedKeep),new FileInfo(userOccupiedCopy)},()=>false,(en,ms)=>en);
    var userOccupiedCandidate=userOccupiedRows.Single(occupiedCandidate=>occupiedCandidate.CanSelect); userOccupiedCandidate.Sel=true;
    Check(!userMove(userOccupiedProfile,userOccupiedCandidate,Guid.NewGuid()) &&
      File.Exists(userOccupiedKeep) && File.Exists(userOccupiedCopy) && File.ReadAllText(userOccupiedSentinel)=="keep" &&
      !File.Exists(Path.Combine(userOccupiedVault,".kemas-vault-v1")),
      "S01 production move refuses unmarked reserved vault without adopting or moving any file");
    // Recovery folder name is reserved even if the durable marker is missing
    // or damaged. Ordinary cleanup must never adopt it or inspect its payloads.
    var protectProfile=Path.Combine(root,"recovery-protection-profile");
    var protectVault=Path.Combine(protectProfile,".KEMAS-Recovery");
    Directory.CreateDirectory(protectVault);
    var protectPayload=Path.Combine(protectVault,"payload.bin");
    var protectNormal=Path.Combine(protectProfile,"normal.bin");
    var protectCopy=Path.Combine(protectProfile,"copy.bin");
    File.WriteAllBytes(protectPayload,sameBytes); File.WriteAllBytes(protectNormal,sameBytes);
    File.WriteAllBytes(protectCopy,sameBytes);
    var protectedDupes=FileOps.FindDuplicateRows(new[]{new FileInfo(protectPayload),new FileInfo(protectNormal),new FileInfo(protectCopy)},()=>false,(en,ms)=>en);
    Check(protectedDupes.Count==2 && protectedDupes.All(row=>!StringComparer.OrdinalIgnoreCase.Equals((string)row.Tag,protectPayload)),
      "S01 Duplicate Finder excludes reserved recovery bytes but retains ordinary duplicate pair");
    int protectRecycleCalls=0;
    Check(!FileOps.RecycleWithShell(new[]{protectNormal,protectPayload},paths=>{protectRecycleCalls++;return true;}) &&
      !FileOps.RecycleWithShell(new[]{protectProfile},paths=>{protectRecycleCalls++;return true;}) &&
      protectRecycleCalls==0,
      "S01 ordinary recycle rejects recovery path and containing profile before shell boundary");
    protectRecycleCalls=0; // independent ordinary sibling control, not a carry-over count
    Check(FileOps.RecycleWithShell(new[]{protectNormal},paths=>{protectRecycleCalls++;return true;}) &&
      protectRecycleCalls==1,"S01 ordinary sibling recycle boundary remains available");
    var protectAlias=Path.Combine(root,"recovery-alias");
    try {
      using(var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
        "/d /c mklink /J \""+protectAlias+"\" \""+protectVault+"\"") {UseShellExecute=false,CreateNoWindow=true})) {
        proc.WaitForExit(); Check(proc.ExitCode==0 && Directory.Exists(protectAlias) &&
          (File.GetAttributes(protectAlias)&FileAttributes.ReparsePoint)!=0,"S01 recovery alias fixture created");
      }
      int aliasRecycleCalls=0;
      Check(!FileOps.RecycleWithShell(new[]{Path.Combine(protectAlias,"payload.bin")},paths=>{aliasRecycleCalls++;return true;}) &&
        aliasRecycleCalls==0 && File.Exists(protectPayload),"S01 ordinary recycle rejects alias resolved into reserved recovery folder");
    } finally {
      if(Directory.Exists(protectAlias) && (File.GetAttributes(protectAlias)&FileAttributes.ReparsePoint)!=0) Directory.Delete(protectAlias,false);
    }
    var protectCache=Path.Combine(protectVault,"App","Cache"); Directory.CreateDirectory(protectCache);
    var protectCacheFile=Path.Combine(protectCache,"bytes.bin"); File.WriteAllText(protectCacheFile,"keep");
    Check(FileOps.CreateCacheRow(protectCache,new[]{protectProfile})==null &&
      FileOps.DirSize(protectCache)==0 && File.Exists(protectCacheFile),
      "S01 cache measurement cannot adopt a folder inside reserved recovery storage");
    var protectNestedRoot=Path.Combine(root,"recovery-empty-parent"); Directory.CreateDirectory(protectNestedRoot);
    var protectNested=Path.Combine(protectNestedRoot,"outer",".KEMAS-Recovery");
    Directory.CreateDirectory(protectNested);
    var protectEmptyOrdinary=Path.Combine(protectNestedRoot,"ordinary"); Directory.CreateDirectory(protectEmptyOrdinary);
    var protectedEmpties=FileOps.FindEmptyFolderRows(protectNestedRoot,()=>false);
    Check(protectedEmpties.Count==1 && StringComparer.OrdinalIgnoreCase.Equals((string)protectedEmpties[0].Tag,protectEmptyOrdinary),
      "S01 empty scanner cannot treat reserved nested recovery folder or parent as empty target");
    var protectCleanerRoot=Path.Combine(root,"recovery-cleaner-profile");
    var protectCleanerVault=Path.Combine(protectCleanerRoot,".KEMAS-Recovery");
    Directory.CreateDirectory(protectCleanerVault);
    var protectCleanerPayload=Path.Combine(protectCleanerVault,"payload.bin");
    var protectCleanerNormal=Path.Combine(protectCleanerRoot,"ordinary.tmp");
    File.WriteAllText(protectCleanerPayload,"synthetic"); File.WriteAllText(protectCleanerNormal,"norm");
    var protectCleaner=new Cleaner();
    var protectCleanerTarget=new CleanTarget{Key="fixture",Folders=()=>new[]{protectCleanerRoot}};
    Check(protectCleaner.TreeSize(protectCleanerRoot)==4 && protectCleaner.Measure(protectCleanerTarget)==4,
      "S01 folder measurement excludes protected recovery bytes but counts ordinary sibling");
    var protectCleanerResult=protectCleaner.Clean(protectCleanerTarget);
    Check(protectCleanerResult.Freed==4 && !File.Exists(protectCleanerNormal) &&
      File.Exists(protectCleanerPayload) && File.ReadAllText(protectCleanerPayload)=="synthetic",
      "S01 automatic folder cleanup never deletes reserved recovery payload");
    var protectDirectRoot=Path.Combine(root,"recovery-direct-profile",".KEMAS-Recovery");
    Directory.CreateDirectory(protectDirectRoot);
    var protectDirectFile=Path.Combine(protectDirectRoot,"payload.bin"); File.WriteAllText(protectDirectFile,"direct");
    var protectDirectTarget=new CleanTarget{Key="fixture",Files=()=>new[]{new FileInfo(protectDirectFile)}};
    Check(new Cleaner().Measure(protectDirectTarget)==0,"S01 explicit Cleaner provider cannot measure reserved recovery payload");
    var protectDirectResult=new Cleaner().Clean(protectDirectTarget);
    Check(protectDirectResult.Freed==0 && File.Exists(protectDirectFile) && File.ReadAllText(protectDirectFile)=="direct",
      "S01 explicit Cleaner provider cannot delete reserved recovery payload");
    var protectOrgRoot=Path.Combine(root,"recovery-organizer-profile");
    var protectOrgVault=Path.Combine(protectOrgRoot,".KEMAS-Recovery"); Directory.CreateDirectory(protectOrgVault);
    var protectOrgPayload=Path.Combine(protectOrgVault,"payload.jpg"); File.WriteAllText(protectOrgPayload,"image");
    File.SetLastWriteTime(protectOrgPayload,DateTime.Now.AddDays(-4));
    var protectOrgNormal=Path.Combine(protectOrgRoot,"outside.jpg"); File.WriteAllText(protectOrgNormal,"outside");
    File.SetLastWriteTime(protectOrgNormal,DateTime.Now.AddDays(-4));
    var protectOrgPlan=Organizer.Plan(new[]{new OrgFolder("Recovery",protectOrgVault,true,false),
      new OrgFolder("Ordinary",protectOrgRoot,true,false)},rules,"Others",0);
    Check(protectOrgPlan.Count==1 && protectOrgPlan[0].Source==protectOrgNormal,
      "S01 organizer preview excludes reserved recovery source while ordinary sibling remains");
    var protectOrgOut=Path.Combine(protectOrgRoot,"output");
    var protectOrgResult=Organizer.Run(new List<PlanItem>{
      new PlanItem{Source=protectOrgPayload,DestDir=protectOrgOut,File="payload.jpg"},
      new PlanItem{Source=protectOrgNormal,DestDir=protectOrgVault,File="outside.jpg"}},()=>false,null);
    Check(protectOrgResult.Moved==0 && protectOrgResult.Skipped.Count==2 && File.Exists(protectOrgPayload) &&
      File.Exists(protectOrgNormal) && !File.Exists(Path.Combine(protectOrgVault,"outside.jpg")),
      "S01 organizer execution refuses recovery vault as source or destination");
    var protectUndoRoot=Path.Combine(root,"recovery-undo-profile");
    var protectUndoVault=Path.Combine(protectUndoRoot,".KEMAS-Recovery"); Directory.CreateDirectory(protectUndoVault);
    var protectUndoPayload=Path.Combine(protectUndoVault,"record.bin"); File.WriteAllText(protectUndoPayload,"keep");
    var protectUndoOriginal=Path.Combine(protectUndoRoot,"outside.bin");
    var protectUndoJournal=Path.Combine(root,"synthetic-protected-undo.tsv");
    File.WriteAllText(protectUndoJournal,protectUndoOriginal+"\t"+protectUndoPayload+"\n");
    var protectUndoResult=Organizer.Undo(protectUndoJournal,null);
    Check(protectUndoResult.Moved==0 && protectUndoResult.Skipped.Count==1 &&
      File.Exists(protectUndoPayload) && !File.Exists(protectUndoOriginal) && File.Exists(protectUndoJournal),
      "S01 organizer undo does not consume quarantine payload or recovery record");
    // Existing explicit Shredder behavior is extracted unchanged in RED.
    // Only disposable synthetic paths may be overwritten or deleted in tests.
    var shredScope=Path.Combine(root,"shredder-fixtures"); Directory.CreateDirectory(shredScope);
    var shredVault=Path.Combine(shredScope,".KEMAS-Recovery"); Directory.CreateDirectory(shredVault);
    var shredNormal=Path.Combine(shredScope,"normal.bin"); File.WriteAllText(shredNormal,"ordinary");
    FileOps.CacheItem shredNormalSnapshot;
    Check(FileOps.TryReadDirectItem(shredNormal,out shredNormalSnapshot) &&
      FileOps.ShredFile(shredNormal,shredNormalSnapshot) && !File.Exists(shredNormal),
      "S01 confirmed ordinary synthetic shred control");
    var shredStaged=Path.Combine(shredScope,"direct-staged.bin"); File.WriteAllText(shredStaged,"recover me");
    FileOps.CacheItem shredDirectSnapshot;
    Check(FileOps.TryReadDirectItem(shredStaged,out shredDirectSnapshot),"S01 synthetic shred recovery snapshot fixture prepared");
    var shredDirect=Path.Combine(shredVault,"direct.bin"); File.Move(shredStaged,shredDirect);
    shredDirectSnapshot.Path=shredDirect;
    Check(!FileOps.ShredFile(shredDirect,shredDirectSnapshot) && File.Exists(shredDirect) &&
      File.ReadAllText(shredDirect)=="recover me","S01 Shredder refuses direct reserved recovery payload before overwrite");
    var shredHardTarget=Path.Combine(shredVault,"hard-target.bin"); File.WriteAllBytes(shredHardTarget,sameBytes);
    var shredHardAlias=Path.Combine(shredScope,"hard-alias.bin");
    using(var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
      "/d /c mklink /H \""+shredHardAlias+"\" \""+shredHardTarget+"\"") {UseShellExecute=false,CreateNoWindow=true})) {
      proc.WaitForExit();
      Check(proc.ExitCode==0 && File.Exists(shredHardAlias),"S01 synthetic recovery hardlink shred fixture created");
    }
    FileOps.CacheItem shredHardSnapshot;
    Check(FileOps.TryReadDirectItem(shredHardAlias,out shredHardSnapshot),"S01 synthetic hardlink alias metadata fixture prepared");
    Check(!FileOps.ShredFile(shredHardAlias,shredHardSnapshot) && File.Exists(shredHardAlias) &&
      File.ReadAllBytes(shredHardTarget).SequenceEqual(sameBytes),"S01 Shredder cannot overwrite recovery bytes through hardlink alias");
    var shredReplace=Path.Combine(shredScope,"replace.bin"); File.WriteAllText(shredReplace,"old bytes");
    FileOps.CacheItem shredReplaceSnapshot;
    Check(FileOps.TryReadDirectItem(shredReplace,out shredReplaceSnapshot),"S01 synthetic shred replacement snapshot prepared");
    var shredOriginalTime=File.GetLastWriteTimeUtc(shredReplace);
    File.Move(shredReplace,shredReplace+".parked"); File.WriteAllText(shredReplace,"new bytes");
    File.SetLastWriteTimeUtc(shredReplace,shredOriginalTime);
    Check(!FileOps.ShredFile(shredReplace,shredReplaceSnapshot) && File.Exists(shredReplace) &&
      File.ReadAllText(shredReplace)=="new bytes" && File.ReadAllText(shredReplace+".parked")=="old bytes",
      "S01 Shredder refuses same-size and same-time substituted file");
    var shredReadonly=Path.Combine(shredScope,"readonly.bin"); File.WriteAllText(shredReadonly,"keep");
    FileOps.CacheItem shredRoSnapshot;
    Check(FileOps.TryReadDirectItem(shredReadonly,out shredRoSnapshot),"S01 synthetic read-only shred snapshot prepared");
    File.SetAttributes(shredReadonly,FileAttributes.ReadOnly);
    try {
      Check(!FileOps.ShredFile(shredReadonly,shredRoSnapshot) && File.Exists(shredReadonly) &&
        (File.GetAttributes(shredReadonly)&FileAttributes.ReadOnly)!=0 && File.ReadAllText(shredReadonly)=="keep",
        "S01 Shredder refuses read-only file without resetting attributes");
    } finally { if(File.Exists(shredReadonly)) File.SetAttributes(shredReadonly,FileAttributes.Normal); }
    var shredLocked=Path.Combine(shredScope,"locked.bin"); File.WriteAllText(shredLocked,"keep");
    FileOps.CacheItem shredLockedSnapshot;
    Check(FileOps.TryReadDirectItem(shredLocked,out shredLockedSnapshot),"S01 synthetic locked shred snapshot prepared");
    using(var guard=new FileStream(shredLocked,FileMode.Open,FileAccess.Read,FileShare.None))
      Check(!FileOps.ShredFile(shredLocked,shredLockedSnapshot),"S01 Shredder refuses exclusively locked file");
    Check(File.ReadAllText(shredLocked)=="keep","S01 locked shred candidate bytes preserved");
    var shredRedirectTarget=Path.Combine(shredScope,"redirect-target"); Directory.CreateDirectory(shredRedirectTarget);
    var shredRedirectFile=Path.Combine(shredRedirectTarget,"target.bin"); File.WriteAllText(shredRedirectFile,"keep");
    FileOps.CacheItem shredRedirectSnapshot;
    Check(FileOps.TryReadDirectItem(shredRedirectFile,out shredRedirectSnapshot),"S01 synthetic shred redirected snapshot prepared");
    var shredRedirect=Path.Combine(shredScope,"redirect-alias");
    try {
      using(var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
        "/d /c mklink /J \""+shredRedirect+"\" \""+shredRedirectTarget+"\"") {UseShellExecute=false,CreateNoWindow=true})) {
        proc.WaitForExit(); Check(proc.ExitCode==0 && Directory.Exists(shredRedirect) &&
          (File.GetAttributes(shredRedirect)&FileAttributes.ReparsePoint)!=0,"S01 synthetic Shredder junction fixture created");
      }
      var shredAliasFile=Path.Combine(shredRedirect,"target.bin"); shredRedirectSnapshot.Path=shredAliasFile;
      Check(!FileOps.ShredFile(shredAliasFile,shredRedirectSnapshot) && File.Exists(shredRedirectFile) &&
        File.ReadAllText(shredRedirectFile)=="keep","S01 Shredder refuses redirected ancestor, preserving target bytes");
    } finally {
      if(Directory.Exists(shredRedirect) && (File.GetAttributes(shredRedirect)&FileAttributes.ReparsePoint)!=0) Directory.Delete(shredRedirect,false);
    }
    // S01 RED: scan and pre-recycle both call the same empty-tree predicate.
    // Untrusted/unvisited descendants must not be treated as verified empty.
    var emptySafetyRoot=Path.Combine(root,"empty-safety");
    Directory.CreateDirectory(emptySafetyRoot);
    var emptyGood=Path.Combine(emptySafetyRoot,"plain");
    var emptyNested=Path.Combine(emptyGood,"nested");
    Directory.CreateDirectory(emptyNested);
    var emptyNonempty=Path.Combine(emptySafetyRoot,"nonempty");
    Directory.CreateDirectory(emptyNonempty);
    File.WriteAllText(Path.Combine(emptyNonempty,"new.txt"),"synthetic");
    Check(FileOps.IsEmptyFolderTree(emptyGood,()=>false), "S01 ordinary nested empty tree is eligible");
    Check(!FileOps.IsEmptyFolderTree(emptyNonempty,()=>false) &&
          !FileOps.IsEmptyFolderTree(Path.Combine(emptySafetyRoot,"missing"),()=>false),
          "S01 nonempty or missing tree is never eligible");
    Check(!FileOps.IsEmptyFolderTree(emptyGood,()=>true), "S01 cancelled empty tree cannot be verified");
    Check(!FileOps.IsEmptyFolderTree(emptyGood,()=>false,1), "S01 empty tree exceeding directory budget cannot be verified");
    var emptyHiddenRoot=Path.Combine(emptySafetyRoot,"hidden-parent");
    var emptyHiddenChild=Path.Combine(emptyHiddenRoot,"protected-child");
    Directory.CreateDirectory(emptyHiddenChild);
    File.SetAttributes(emptyHiddenChild,File.GetAttributes(emptyHiddenChild)|FileAttributes.Hidden);
    try {
      Check(!FileOps.IsEmptyFolderTree(emptyHiddenRoot,()=>false), "S01 hidden descendant prevents empty tree recycle");
    } finally { File.SetAttributes(emptyHiddenChild,File.GetAttributes(emptyHiddenChild)&~FileAttributes.Hidden); }
    var emptyLinkContainer=Path.Combine(emptySafetyRoot,"link-parent");
    var emptyLinkTarget=Path.Combine(emptySafetyRoot,"link-target");
    var emptyLink=Path.Combine(emptyLinkContainer,"junction");
    Directory.CreateDirectory(emptyLinkContainer);
    Directory.CreateDirectory(Path.Combine(emptyLinkTarget,"nested"));
    try {
      using (var emptyLinkProcess=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
        "/d /c mklink /J \""+emptyLink+"\" \""+emptyLinkTarget+"\"") { UseShellExecute=false, CreateNoWindow=true })) {
        emptyLinkProcess.WaitForExit();
        Check(emptyLinkProcess.ExitCode==0 && Directory.Exists(emptyLink) &&
          (File.GetAttributes(emptyLink)&FileAttributes.ReparsePoint)!=0, "S01 synthetic empty-tree junction fixture created");
      }
      Check(!FileOps.IsEmptyFolderTree(emptyLinkContainer,()=>false), "S01 nested junction prevents empty tree recycle");
      Check(!FileOps.IsEmptyFolderTree(emptyLink,()=>false), "S01 junction itself never qualifies as empty tree");
      Check(!FileOps.IsEmptyFolderTree(Path.Combine(emptyLink,"nested"),()=>false), "S01 redirected ancestor prevents empty tree recycle");
      Check(Directory.Exists(Path.Combine(emptyLinkTarget,"nested")), "S01 synthetic empty junction target remains intact");
    } finally {
      if (Directory.Exists(emptyLink) && (File.GetAttributes(emptyLink)&FileAttributes.ReparsePoint)!=0) Directory.Delete(emptyLink,false);
    }
    // S01 RED: exercise the actual outer scanner with a synthetic profile
    // root, not the current Windows user's personal folders.
    var emptyScanRoot=Path.Combine(root,"empty-scan-profile");
    Directory.CreateDirectory(emptyScanRoot);
    var emptyScanPlain=Path.Combine(emptyScanRoot,"ordinary");
    var emptyScanNested=Path.Combine(emptyScanPlain,"nested");
    var emptyScanParent=Path.Combine(emptyScanRoot,"mixed");
    var emptyScanSibling=Path.Combine(emptyScanParent,"empty-child");
    Directory.CreateDirectory(emptyScanNested); Directory.CreateDirectory(emptyScanSibling);
    File.WriteAllText(Path.Combine(emptyScanParent,"keep.txt"),"synthetic");
    var emptyScanAppData=Path.Combine(emptyScanRoot,"appdata");
    var emptyScanDot=Path.Combine(emptyScanRoot,".settings");
    Directory.CreateDirectory(emptyScanAppData); Directory.CreateDirectory(emptyScanDot);
    var emptyScanRows=FileOps.FindEmptyFolderRows(emptyScanRoot,()=>false);
    Check(emptyScanRows.Any(x=>(string)x.Tag==emptyScanPlain) &&
          emptyScanRows.Any(x=>(string)x.Tag==emptyScanSibling) &&
          !emptyScanRows.Any(x=>(string)x.Tag==emptyScanNested || (string)x.Tag==emptyScanParent || (string)x.Tag==emptyScanRoot),
          "S01 outer empty scan returns topmost eligible trees and safe empty siblings only");
    Check(!emptyScanRows.Any(x=>(string)x.Tag==emptyScanAppData || (string)x.Tag==emptyScanDot),
          "S01 outer empty scan excludes case-insensitive AppData and dot directories");
    var emptyScanBudget=Path.Combine(root,"empty-scan-budget");
    Directory.CreateDirectory(emptyScanBudget);
    for (int scanIndex=0;scanIndex<4;scanIndex++) Directory.CreateDirectory(Path.Combine(emptyScanBudget,"child-"+scanIndex));
    Check(FileOps.FindEmptyFolderRows(emptyScanBudget,()=>false,100,1,100).Count==1,
          "S01 outer empty scan enforces row cap inside sibling enumeration");
    Check(FileOps.FindEmptyFolderRows(emptyScanBudget,()=>false,1,100,100).Count==0,
          "S01 outer empty scan fails closed on directory budget");
    Check(FileOps.FindEmptyFolderRows(emptyScanBudget,()=>false,100,100,1).Count==0,
          "S01 outer empty scan fails closed on entry budget");
    int emptyScanCancelChecks=0;
    Check(FileOps.FindEmptyFolderRows(emptyScanBudget,()=>++emptyScanCancelChecks>=4).Count==0 && emptyScanCancelChecks>=4,
          "S01 outer empty scan discards results when cancelled during traversal");
    var emptyScanHidden=Path.Combine(root,"hidden-scan-root");
    Directory.CreateDirectory(Path.Combine(emptyScanHidden,"child"));
    File.SetAttributes(emptyScanHidden,File.GetAttributes(emptyScanHidden)|FileAttributes.Hidden);
    try {
      Check(FileOps.FindEmptyFolderRows(emptyScanHidden,()=>false).Count==0,
            "S01 outer empty scan refuses a hidden source root");
    } finally { File.SetAttributes(emptyScanHidden,File.GetAttributes(emptyScanHidden)&~FileAttributes.Hidden); }
    // S01 RED: the action must preserve the exact scan scope and selected
    // directory identity, not act solely on a path that happens to be empty.
    var emptyActionRoot=Path.Combine(root,"empty-action-profile");
    var emptyActionDir=Path.Combine(emptyActionRoot,"ordinary");
    var emptyActionOutside=Path.Combine(root,"empty-action-profile-other");
    var emptyActionApp=Path.Combine(emptyActionRoot,"appdata");
    var emptyActionDot=Path.Combine(emptyActionRoot,".settings");
    var emptyActionHidden=Path.Combine(emptyActionRoot,"hidden-parent");
    var emptyActionHiddenChild=Path.Combine(emptyActionHidden,"child");
    Directory.CreateDirectory(emptyActionDir); Directory.CreateDirectory(emptyActionOutside);
    Directory.CreateDirectory(emptyActionApp); Directory.CreateDirectory(emptyActionDot);
    Directory.CreateDirectory(emptyActionHiddenChild);
    try {
      var emptyActionRow=FileOps.FindEmptyFolderRows(emptyActionRoot,()=>false).Single(x=>(string)x.Tag==emptyActionDir);
      emptyActionRow.Sel=true;
      int emptyActionCalls=0;
      string[] emptyActionPaths=null;
      Func<IEnumerable<string>,bool> emptyActionBoundary=paths=>{ emptyActionCalls++; emptyActionPaths=paths.ToArray(); return true; };
      Func<bool> emptyActionRefused=()=>{
        emptyActionCalls=0;
        return !FileOps.RecycleEmptyFolder(emptyActionRoot,emptyActionRow,emptyActionBoundary) && emptyActionCalls==0;
      };
      Check(FileOps.RecycleEmptyFolder(emptyActionRoot,emptyActionRow,emptyActionBoundary) && emptyActionCalls==1 &&
        emptyActionPaths.SequenceEqual(new[]{emptyActionDir}), "S01 eligible empty row reaches only exact selected directory boundary");
      foreach (var protectedActionPath in new[]{emptyActionRoot,emptyActionOutside,emptyActionApp,emptyActionDot,emptyActionHiddenChild}) {
        if (protectedActionPath==emptyActionHiddenChild)
          File.SetAttributes(emptyActionHidden,File.GetAttributes(emptyActionHidden)|FileAttributes.Hidden);
        emptyActionRow.Tag=protectedActionPath;
        Check(emptyActionRefused(),"S01 empty action rejects scope root, outside or excluded path: "+Path.GetFileName(protectedActionPath));
      }
      emptyActionRow.Tag=emptyActionDir;
      emptyActionRow.Sel=false;
      Check(emptyActionRefused(),"S01 empty action refuses unselected row");
      emptyActionRow.Sel=true;
      var emptyActionNewFile=Path.Combine(emptyActionDir,"late.txt");
      File.WriteAllText(emptyActionNewFile,"synthetic");
      Check(emptyActionRefused() && File.Exists(emptyActionNewFile),"S01 empty action refuses file arriving after scan");
      File.Delete(emptyActionNewFile);
      var emptyActionParked=Path.Combine(emptyActionRoot,"parked");
      Directory.Move(emptyActionDir,emptyActionParked);
      Directory.CreateDirectory(emptyActionDir);
      Check(emptyActionRefused() && Directory.Exists(emptyActionParked) && Directory.Exists(emptyActionDir),
        "S01 empty action refuses different directory identity substituted after scan");
    } finally { File.SetAttributes(emptyActionHidden,File.GetAttributes(emptyActionHidden)&~FileAttributes.Hidden); }
    // Native late arrivals: actual Windows handoff with synthetic empty
    // directory. The diagnostic schedules one new file after initial checks.
    foreach (var emptyLateHook in new[]{"SetOperationFlags hr=0x","PreDeleteItem flags=0x"}) {
      var emptyLateRoot=Path.Combine(root,"empty-late-"+Guid.NewGuid().ToString("N"));
      var emptyLateDir=Path.Combine(emptyLateRoot,"selected");
      Directory.CreateDirectory(emptyLateDir);
      var emptyLateRow=FileOps.FindEmptyFolderRows(emptyLateRoot,()=>false).Single(x=>(string)x.Tag==emptyLateDir);
      emptyLateRow.Sel=true;
      var emptyLateFile=Path.Combine(emptyLateDir,"new.bin");
      bool emptyLateAttempted=false;
      var emptyLateResult=FileOps.VerifyLegacyEmptyFolderNative(emptyLateRoot,emptyLateRow,message=>{
        Console.WriteLine("INFO native empty late "+message);
        if (emptyLateAttempted || !message.StartsWith(emptyLateHook,StringComparison.Ordinal)) return;
        File.WriteAllBytes(emptyLateFile,differentBytes);
        emptyLateAttempted=true;
      });
      Console.WriteLine("INFO native empty late hook="+emptyLateHook+", attempted="+emptyLateAttempted+
        ", result="+emptyLateResult+", file exists="+File.Exists(emptyLateFile));
      Check(emptyLateAttempted,"S01 native empty action late-arrival injection reached: "+emptyLateHook);
      Check(!emptyLateResult && File.Exists(emptyLateFile) && File.ReadAllBytes(emptyLateFile).SequenceEqual(differentBytes),
        "S01 native empty action refuses newly arrived synthetic file: "+emptyLateHook);
    }
    var emptyNativeRoot=Path.Combine(root,"empty-native-control");
    var emptyNativeDir=Path.Combine(emptyNativeRoot,"selected");
    Directory.CreateDirectory(Path.Combine(emptyNativeDir,"nested"));
    var emptyNativeRow=FileOps.FindEmptyFolderRows(emptyNativeRoot,()=>false).Single(x=>(string)x.Tag==emptyNativeDir);
    emptyNativeRow.Sel=true;
    Check(FileOps.VerifyLegacyEmptyFolderNative(emptyNativeRoot,emptyNativeRow,
      message=>Console.WriteLine("INFO native empty control "+message)) && !Directory.Exists(emptyNativeDir) && Directory.Exists(emptyNativeRoot),
      "S01 unchanged scanned empty tree recycles only selected directory using native guard");
    // Approved S01 scan-only scope: the production action must fail closed,
    // even for a completely empty, selected synthetic tree.
    var emptyReadOnlyRoot=Path.Combine(root,"empty-readonly-control");
    var emptyReadOnlyDir=Path.Combine(emptyReadOnlyRoot,"selected");
    Directory.CreateDirectory(emptyReadOnlyDir);
    var emptyReadOnlyRow=FileOps.FindEmptyFolderRows(emptyReadOnlyRoot,()=>false).Single(x=>(string)x.Tag==emptyReadOnlyDir);
    emptyReadOnlyRow.Sel=true;
    Check(!FileOps.RecycleEmptyFolderNative(emptyReadOnlyRoot,emptyReadOnlyRow) && Directory.Exists(emptyReadOnlyDir),
      "S01 owner-approved scan-only empty folders refuses production recycle, retaining selected directory");
    // S01 RED: shared cache paths. All file writes and deletes in these
    // fixtures are confined to the synthetic temp tree; never use real caches.
    var cacheSafetyScope=Path.Combine(root,"cache-safety-scope");
    var cacheSafetyOrdinary=Path.Combine(cacheSafetyScope,"App","Cache");
    Directory.CreateDirectory(Path.Combine(cacheSafetyOrdinary,"nested"));
    File.WriteAllText(Path.Combine(cacheSafetyOrdinary,"nested","normal.bin"),"1234567");
    Check(FileOps.DirSize(cacheSafetyOrdinary)==7,"S01 normal synthetic cache measurement control");
    Check(FileOps.EmptyDir(cacheSafetyOrdinary,new[]{cacheSafetyScope})==7 &&
      Directory.Exists(cacheSafetyOrdinary) && !Directory.EnumerateFileSystemEntries(cacheSafetyOrdinary).Any(),
      "S01 normal synthetic cache clears contents but retains cache root");
    var cacheProtectedScope=Path.Combine(root,"cache-protected-scope");
    Directory.CreateDirectory(cacheProtectedScope);
    var cacheScopeMarker=Path.Combine(cacheProtectedScope,"scope-marker.txt");
    File.WriteAllText(cacheScopeMarker,"keep-root");
    var cacheOutScope=Path.Combine(root,"cache-safety-scope-other","Cache");
    Directory.CreateDirectory(cacheOutScope);
    var cacheOutMarker=Path.Combine(cacheOutScope,"keep.txt");
    File.WriteAllText(cacheOutMarker,"keep-outside");
    var cacheNonCache=Path.Combine(cacheSafetyScope,"App","Settings");
    Directory.CreateDirectory(cacheNonCache);
    var cacheSettingsMarker=Path.Combine(cacheNonCache,"keep.txt");
    File.WriteAllText(cacheSettingsMarker,"keep-settings");
    Check(FileOps.EmptyDir(cacheProtectedScope,new[]{cacheProtectedScope})==0 && File.Exists(cacheScopeMarker),
      "S01 cache cleanup refuses allowed scope root itself");
    Check(FileOps.EmptyDir(cacheOutScope,new[]{cacheSafetyScope})==0 && File.Exists(cacheOutMarker),
      "S01 cache cleanup refuses prefix-sharing outside scope");
    Check(FileOps.EmptyDir(cacheNonCache,new[]{cacheSafetyScope})==0 && File.Exists(cacheSettingsMarker),
      "S01 cache cleanup refuses unrecognized non-cache directory");
    var cacheRelative=Path.Combine(cacheSafetyScope,"RelativeApp","Cache");
    Directory.CreateDirectory(cacheRelative);
    var cacheRelativeFile=Path.Combine(cacheRelative,"keep.txt");
    File.WriteAllText(cacheRelativeFile,"relative");
    var cachePreviousCwd=Environment.CurrentDirectory;
    try {
      Environment.CurrentDirectory=cacheRelative;
      Check(FileOps.DirSize(".")==0,"S01 cache measurement refuses relative path");
      Check(FileOps.EmptyDir(".",new[]{cacheSafetyScope})==0 && File.Exists(cacheRelativeFile),
        "S01 cache cleanup refuses relative path");
    } finally { Environment.CurrentDirectory=cachePreviousCwd; }
    foreach (var cacheLinkCase in new[]{"nested","root","ancestor"}) {
      var cacheLinkFixture=Path.Combine(root,"cache-link-"+cacheLinkCase);
      var cacheAllowed=Path.Combine(cacheLinkFixture,"allowed");
      var cacheApp=Path.Combine(cacheAllowed,"App");
      var cacheUnrelated=Path.Combine(cacheLinkFixture,"unrelated");
      Directory.CreateDirectory(cacheApp); Directory.CreateDirectory(cacheUnrelated);
      string cacheSelected,cacheJunction,cacheTargetFile,cacheLocalMarker=null;
      if (cacheLinkCase=="nested") {
        cacheSelected=Path.Combine(cacheApp,"Cache");
        Directory.CreateDirectory(cacheSelected);
        cacheJunction=Path.Combine(cacheSelected,"junction");
        cacheTargetFile=Path.Combine(cacheUnrelated,"outside.txt");
        cacheLocalMarker=Path.Combine(cacheSelected,"own.txt");
        File.WriteAllText(cacheLocalMarker,"own");
      } else if (cacheLinkCase=="root") {
        cacheSelected=Path.Combine(cacheApp,"Cache");
        cacheJunction=cacheSelected;
        cacheTargetFile=Path.Combine(cacheUnrelated,"outside.txt");
      } else {
        cacheJunction=Path.Combine(cacheApp,"redirected");
        cacheSelected=Path.Combine(cacheJunction,"Cache");
        Directory.CreateDirectory(Path.Combine(cacheUnrelated,"Cache"));
        cacheTargetFile=Path.Combine(cacheUnrelated,"Cache","outside.txt");
      }
      File.WriteAllText(cacheTargetFile,"unrelated");
      try {
        using (var cacheJunctionProcess=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
          "/d /c mklink /J \""+cacheJunction+"\" \""+cacheUnrelated+"\"") { UseShellExecute=false, CreateNoWindow=true })) {
          cacheJunctionProcess.WaitForExit();
          Check(cacheJunctionProcess.ExitCode==0 && Directory.Exists(cacheJunction) &&
            (File.GetAttributes(cacheJunction)&FileAttributes.ReparsePoint)!=0,"S01 cache synthetic junction created: "+cacheLinkCase);
        }
        Check(FileOps.DirSize(cacheSelected)==0,"S01 cache measurement refuses redirected tree: "+cacheLinkCase);
        Check(FileOps.EmptyDir(cacheSelected,new[]{cacheAllowed})==0 &&
          File.Exists(cacheTargetFile) && File.ReadAllText(cacheTargetFile)=="unrelated" &&
          (cacheLocalMarker==null || File.Exists(cacheLocalMarker)) && Directory.Exists(cacheJunction),
          "S01 cache cleanup preserves entire ambiguous tree and unrelated target: "+cacheLinkCase);
      } finally {
        // Never follow a junction in fixture teardown.
        if (Directory.Exists(cacheJunction) && (File.GetAttributes(cacheJunction)&FileAttributes.ReparsePoint)!=0)
          Directory.Delete(cacheJunction,false);
      }
    }
    var cacheLockedDir=Path.Combine(cacheSafetyScope,"LockedApp","Cache");
    Directory.CreateDirectory(cacheLockedDir);
    var cacheLockedFile=Path.Combine(cacheLockedDir,"locked.bin");
    var cacheReadonlyFile=Path.Combine(cacheLockedDir,"readonly.bin");
    File.WriteAllText(cacheLockedFile,"locked"); File.WriteAllText(cacheReadonlyFile,"readonly");
    File.SetAttributes(cacheReadonlyFile,File.GetAttributes(cacheReadonlyFile)|FileAttributes.ReadOnly);
    try {
      using (var cacheLock=new FileStream(cacheLockedFile,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)) {
        Check(FileOps.EmptyDir(cacheLockedDir,new[]{cacheSafetyScope})==0 &&
          File.Exists(cacheLockedFile) && File.Exists(cacheReadonlyFile) &&
          (File.GetAttributes(cacheReadonlyFile)&FileAttributes.ReadOnly)!=0,
          "S01 cache preserves locked/read-only files without changing attributes");
      }
    } finally { File.SetAttributes(cacheReadonlyFile,File.GetAttributes(cacheReadonlyFile)&~FileAttributes.ReadOnly); }
    // S01 RED: actual discovery helpers, isolated fake app-data and browser profiles.
    var discoverRoot=Path.Combine(root,"cache-discovery");
    var discoverBrowser=Path.Combine(discoverRoot,"Browser","Profiles");
    var discoverProfile=Path.Combine(discoverBrowser,"Default");
    var discoverCache=Path.Combine(discoverProfile,"Cache");
    var discoverWorker=Path.Combine(discoverProfile,"Service Worker","CacheStorage");
    Directory.CreateDirectory(discoverCache); Directory.CreateDirectory(discoverWorker);
    var discoverOutside=Path.Combine(root,"cache-discovery-outside");
    Directory.CreateDirectory(Path.Combine(discoverOutside,"Cache"));
    var discoverAlias=Path.Combine(discoverBrowser,"Redirected");
    try {
      using (var discoverProcess=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
        "/d /c mklink /J \""+discoverAlias+"\" \""+discoverOutside+"\"") { UseShellExecute=false, CreateNoWindow=true })) {
        discoverProcess.WaitForExit();
        Check(discoverProcess.ExitCode==0 && Directory.Exists(discoverAlias) &&
          (File.GetAttributes(discoverAlias)&FileAttributes.ReparsePoint)!=0,"S01 discovery junction created");
      }
      var deepDiscovered=FileOps.DiscoverDeepCaches(new[]{discoverRoot},()=>false);
      var browserDiscovered=FileOps.DiscoverBrowserCaches(discoverBrowser,new[]{discoverRoot},()=>false);
      Check(deepDiscovered.Any(x=>x.Item2==discoverCache) && browserDiscovered.Contains(discoverCache) &&
        browserDiscovered.Contains(discoverWorker),"S01 ordinary deep/browser discovery control");
      Check(deepDiscovered.Any(x=>x.Item2==discoverWorker),"S01 deep discovery recognizes intended Service Worker cache leaf");
      Check(!deepDiscovered.Any(x=>x.Item2.StartsWith(discoverAlias+"\\",StringComparison.OrdinalIgnoreCase)),
        "S01 deep discovery rejects redirected ancestors before offering candidates");
      Check(!browserDiscovered.Any(x=>x.StartsWith(discoverAlias+"\\",StringComparison.OrdinalIgnoreCase)),
        "S01 browser discovery rejects redirected profiles before offering candidates");
      Check(FileOps.DiscoverBrowserCaches(discoverOutside,new[]{discoverRoot},()=>false).Count==0,
        "S01 browser discovery refuses outside allowed scope");
      Check(FileOps.DiscoverDeepCaches(new[]{discoverRoot},()=>true).Count==0 &&
        FileOps.DiscoverBrowserCaches(discoverBrowser,new[]{discoverRoot},()=>true).Count==0,
        "S01 cache discovery cancels before returning candidates");
      Check(FileOps.DiscoverDeepCaches(new[]{discoverRoot},()=>false,1).Count==0 &&
        FileOps.DiscoverBrowserCaches(discoverBrowser,new[]{discoverRoot},()=>false,1).Count==0,
        "S01 cache discovery rejects incomplete directory budget");
      var duplicateDiscover=FileOps.DiscoverDeepCaches(new[]{discoverRoot,discoverRoot},()=>false);
      Check(duplicateDiscover.Select(x=>x.Item2).Distinct(StringComparer.OrdinalIgnoreCase).Count()==duplicateDiscover.Count,
        "S01 deep discovery deduplicates overlapping supplied roots");
    } finally {
      if (Directory.Exists(discoverAlias) && (File.GetAttributes(discoverAlias)&FileAttributes.ReparsePoint)!=0)
        Directory.Delete(discoverAlias,false);
    }
    // S01 RED: actual selected cache row action must not rescan and delete
    // a different set than the one measured for the user's review.
    var cacheSnapshotScope=Path.Combine(root,"cache-snapshot-scope");
    Directory.CreateDirectory(cacheSnapshotScope);
    foreach (var snapshotCase in new[]{"normal","unselected","forged","tamper","directory-swap","file-swap","modified","late","missing"}) {
      var snapDir=Path.Combine(cacheSnapshotScope,snapshotCase,"Cache");
      Directory.CreateDirectory(snapDir);
      var snapFirst=Path.Combine(snapDir,"first.bin");
      var snapOther=Path.Combine(snapDir,"other.bin");
      File.WriteAllText(snapFirst,"first"); File.WriteAllText(snapOther,"other");
      var snapRow=FileOps.CreateCacheRow(snapDir,new[]{cacheSnapshotScope});
      Check(snapRow!=null && snapRow.Num==10,"S01 cache snapshot scan measures exact fixture: "+snapshotCase);
      snapRow.Sel=true;
      var snapTarget=snapDir;
      if (snapshotCase=="unselected") snapRow.Sel=false;
      if (snapshotCase=="forged") snapRow=new ModRow { Tag=snapDir, Num=10, Sel=true };
      if (snapshotCase=="tamper") {
        snapTarget=Path.Combine(cacheSnapshotScope,"tampered-target","Cache");
        Directory.CreateDirectory(snapTarget);
        File.WriteAllText(Path.Combine(snapTarget,"keep.bin"),"keep");
        snapRow.Tag=snapTarget;
      }
      if (snapshotCase=="directory-swap") {
        Directory.Move(snapDir,snapDir+"-parked");
        Directory.CreateDirectory(snapDir);
        File.WriteAllText(snapFirst,"first"); File.WriteAllText(snapOther,"other");
      }
      if (snapshotCase=="file-swap") {
        File.Move(snapFirst,snapFirst+".parked");
        File.WriteAllText(snapFirst,"first");
      }
      if (snapshotCase=="modified") {
        File.WriteAllText(snapFirst,"CHNGE");
        File.SetLastWriteTimeUtc(snapFirst,DateTime.UtcNow.AddDays(-3));
      }
      if (snapshotCase=="late") File.WriteAllText(Path.Combine(snapDir,"new.bin"),"new");
      if (snapshotCase=="missing") File.Delete(snapFirst);
      var cacheSnapRemoved=FileOps.CleanCacheRow(snapRow,new[]{cacheSnapshotScope});
      if (snapshotCase=="normal") Check(cacheSnapRemoved==10 && Directory.Exists(snapDir) &&
        !File.Exists(snapFirst) && !File.Exists(snapOther),"S01 unchanged selected cache snapshot cleans exact measured fixture");
      else Check(cacheSnapRemoved==0 && File.Exists(snapOther) &&
        (snapshotCase=="missing" || File.Exists(snapFirst)) &&
        (snapshotCase!="tamper" || File.Exists(Path.Combine(snapTarget,"keep.bin"))) &&
        (snapshotCase!="late" || File.Exists(Path.Combine(snapDir,"new.bin"))),
        "S01 cache snapshot rejects changed or unauthorized action and preserves fixture: "+snapshotCase);
    }
    // Additional actual handle controls for the selected-snapshot path.
    var snapshotLinkDir=Path.Combine(cacheSnapshotScope,"HardlinkApp","Cache");
    Directory.CreateDirectory(snapshotLinkDir);
    var snapshotLinkSource=Path.Combine(root,"snapshot-link-source.bin");
    var snapshotLinkFile=Path.Combine(snapshotLinkDir,"alias.bin");
    File.WriteAllText(snapshotLinkSource,"outside");
    using (var snapshotLinkProc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
      "/d /c mklink /H \""+snapshotLinkFile+"\" \""+snapshotLinkSource+"\"") { UseShellExecute=false, CreateNoWindow=true })) {
      snapshotLinkProc.WaitForExit();
      Check(snapshotLinkProc.ExitCode==0 && File.Exists(snapshotLinkFile),"S01 synthetic cache hardlink created");
    }
    var snapshotLinkRow=FileOps.CreateCacheRow(snapshotLinkDir,new[]{cacheSnapshotScope});
    snapshotLinkRow.Sel=true;
    Check(FileOps.CleanCacheRow(snapshotLinkRow,new[]{cacheSnapshotScope})==0 &&
      File.Exists(snapshotLinkFile) && File.ReadAllText(snapshotLinkSource)=="outside",
      "S01 selected cache snapshot leaves multiply-linked file and unrelated bytes intact");
    var snapshotLockedDir=Path.Combine(cacheSnapshotScope,"LockedApp","Cache");
    Directory.CreateDirectory(snapshotLockedDir);
    var snapshotLockedFile=Path.Combine(snapshotLockedDir,"locked.bin");
    File.WriteAllText(snapshotLockedFile,"locked");
    var snapshotLockedRow=FileOps.CreateCacheRow(snapshotLockedDir,new[]{cacheSnapshotScope});
    snapshotLockedRow.Sel=true;
    using (var snapshotLockedHandle=new FileStream(snapshotLockedFile,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)) {
      Check(FileOps.CleanCacheRow(snapshotLockedRow,new[]{cacheSnapshotScope})==0 && File.Exists(snapshotLockedFile),
        "S01 selected cache snapshot leaves locked file intact");
    }
    // --- cleaner
    var junk=Path.Combine(root,"junk"); Directory.CreateDirectory(Path.Combine(junk,"sub","deep"));
    File.WriteAllText(Path.Combine(junk,"old.tmp"),new string('x',1000)); File.SetLastWriteTime(Path.Combine(junk,"old.tmp"),DateTime.Now.AddDays(-3));
    File.WriteAllText(Path.Combine(junk,"recent.tmp"),new string('x',500));
    File.WriteAllText(Path.Combine(junk,"sub","deep","z.log"),new string('y',2000)); File.SetLastWriteTime(Path.Combine(junk,"sub","deep","z.log"),DateTime.Now.AddDays(-3));
    var c=new Cleaner{SkipRecentTemp=true};
    Check(c.TreeSize(junk)==3500, "tree size");
    c.ClearFolder(junk,true);
    Check(File.Exists(Path.Combine(junk,"recent.tmp")) && !File.Exists(Path.Combine(junk,"old.tmp")) && !Directory.Exists(Path.Combine(junk,"sub")), "temp clean keeps <24h files, removes old + empty dirs");
    var t=new CleanTarget{Key="x",Folders=()=>new[]{junk},Custom=()=>{throw new CleanException("err_recycle");}};
    var r=c.Clean(t);
    Check(r.State==ItemState.Partial && r.Notes.Contains("err_recycle") && r.Freed==500, "failed step -> partial, rest still cleaned ("+r.State+","+r.Freed+")");
    { var th=Path.Combine(junk,"Microsoft","Windows","Themes"); Directory.CreateDirectory(th); File.WriteAllText(Path.Combine(th,"TranscodedWallpaper"),"w"); File.SetLastWriteTime(Path.Combine(th,"TranscodedWallpaper"),DateTime.Now.AddDays(-9));
      File.WriteAllText(Path.Combine(junk,"old2.tmp"),"x"); File.SetLastWriteTime(Path.Combine(junk,"old2.tmp"),DateTime.Now.AddDays(-9));
      c.ClearFolder(junk,true);
      Check(File.Exists(Path.Combine(th,"TranscodedWallpaper")) && !File.Exists(Path.Combine(junk,"old2.tmp")), "wallpaper cache survives, other old temp removed"); }
    { var g=new CleanTarget{Key="g",Folders=()=>new[]{junk},Guard=()=>"note_wu_pending"}; var gr=c.Clean(g); Check(gr.State==ItemState.Skipped && gr.Notes.Contains("note_wu_pending") && gr.Freed==0, "guard skips item"); }
    { var d=CleanTargetsDefaults(); Check(!d.Contains("prefetch") && !d.Contains("recycle") && d.Contains("usertemp"), "prefetch+recycle off by default"); Check(!new Settings().TrimRamOnSmart, "RAM trim off by default"); }
    Check(Memory.IsShell("explorer") && Memory.IsShell("Explorer.exe") && Memory.IsShell("dwm") && !Memory.IsShell("notepad") && Memory.Kill("explorer")==0, "explorer is never trimmed or ended");
    Check(!c.ClearFolder("/",false) && !c.ClearFolder(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),false), "refuses to clear protected roots");
    var lockedRoot=Path.Combine(root,"locked"); Directory.CreateDirectory(lockedRoot);
    var lockedFile=Path.Combine(lockedRoot,"inuse.tmp"); File.WriteAllText(lockedFile,"hold");
    using (var held=new FileStream(lockedFile,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
      var guarded=new Cleaner { RemoveLockedAtRestart=false };
      var lockedResult=guarded.Clean(new CleanTarget { Key="fixture", Folders=()=>new[]{lockedRoot} });
      Check(lockedResult.State==ItemState.Partial && lockedResult.Locked==1 && File.Exists(lockedFile), "locked cleanup stays partial and retains the file");
    }
    var keep=Path.Combine(root,"keep"); var link=Path.Combine(root,"test-junction"); Directory.CreateDirectory(keep);
    var keepFile=Path.Combine(keep,"keep.txt"); File.WriteAllText(keepFile,"leave me");
    using (var jp=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c mklink /J \"" + link + "\" \"" + keep + "\"") { UseShellExecute=false, CreateNoWindow=true })) {
      jp.WaitForExit();
      Check(jp.ExitCode==0 && !c.ClearFolder(link,false) && File.Exists(keepFile), "redirected root is not traversed or cleaned");
    }
    // A normal-looking child reached through a redirected ancestor must also be protected.
    var safeChild=Path.Combine(keep,"nested"); Directory.CreateDirectory(safeChild);
    var protectedChild=Path.Combine(safeChild,"protected.txt"); File.WriteAllText(protectedChild,"do not remove");
    var redirectedChild=Path.Combine(link,"nested");
    var redirectedSize=c.TreeSize(redirectedChild);
    var redirectedClean=c.ClearFolder(redirectedChild,false);
    Check(redirectedSize==0, "redirected ancestor is not scanned");
    Check(!redirectedClean && File.Exists(protectedChild), "redirected ancestor is not cleaned");
    // K-04: the explicit Files provider must not bypass the directory guard.
    var directNormal=Path.Combine(root,"direct-normal.log");
    File.WriteAllText(directNormal,"normal");
    var directNormalTarget=new CleanTarget { Key="fixture", Files=()=>new[]{new FileInfo(directNormal)} };
    Check(c.Measure(directNormalTarget)==6,"K-04 direct ordinary file measured");
    var directNormalResult=c.Clean(directNormalTarget);
    Check(directNormalResult.State==ItemState.Done && directNormalResult.Freed==6 && !File.Exists(directNormal),"K-04 direct ordinary file cleaned");
    var directProtected=Path.Combine(safeChild,"direct-protected.log");
    File.WriteAllText(directProtected,"direct marker");
    var directAlias=Path.Combine(redirectedChild,"direct-protected.log");
    Check(File.Exists(directAlias) && File.ReadAllText(directAlias)=="direct marker","K-04 direct redirected fixture resolves to synthetic marker");
    var directRedirectTarget=new CleanTarget { Key="fixture", Files=()=>new[]{new FileInfo(directAlias)} };
    Check(c.Measure(directRedirectTarget)==0,"K-04 direct file under redirected ancestor is not measured");
    var directRedirectResult=c.Clean(directRedirectTarget);
    Check(directRedirectResult.State!=ItemState.Done && directRedirectResult.Freed==0 &&
      File.Exists(directProtected) && File.ReadAllText(directProtected)=="direct marker",
      "K-04 direct file under redirected ancestor is refused and marker survives");
    if (Directory.Exists(link)) Directory.Delete(link);
    // K-04: preparation occurs after measurement, before explicit file deletion.
    foreach (var directCase in new[]{"replace","modify","missing","late"})
    {
      var actionDir=Path.Combine(root,"direct-action-"+directCase);
      Directory.CreateDirectory(actionDir);
      var actionPath=Path.Combine(actionDir,"target.log");
      var oldPath=Path.Combine(actionDir,"original.keep");
      var latePath=Path.Combine(actionDir,"late.log");
      File.WriteAllText(actionPath,"before");
      var directActionTarget=new CleanTarget { Key="fixture",
        Files=()=> Directory.GetFiles(actionDir,"*.log").Select(p=>new FileInfo(p)),
        Before=()=> {
          if (directCase=="replace") { File.Move(actionPath,oldPath); File.WriteAllText(actionPath,"newest"); }
          if (directCase=="modify") { File.WriteAllText(actionPath,"newest"); File.SetLastWriteTimeUtc(actionPath,DateTime.UtcNow.AddHours(-2)); }
          if (directCase=="missing") File.Move(actionPath,oldPath);
          if (directCase=="late") File.WriteAllText(latePath,"newest");
        }
      };
      var directActionResult=new Cleaner().Clean(directActionTarget);
      if (directCase=="late")
        Check(!File.Exists(actionPath) && File.Exists(latePath) && File.ReadAllText(latePath)=="newest" &&
          directActionResult.Freed==6,"K-04 explicit action cleans measured file only, leaves late provider entry");
      else
        Check(directActionResult.State!=ItemState.Done && directActionResult.Freed==0 &&
          (directCase=="missing" || (File.Exists(actionPath) && File.ReadAllText(actionPath)=="newest")) &&
          (directCase=="modify" || (File.Exists(oldPath) && File.ReadAllText(oldPath)=="before")),
          "K-04 explicit action refuses changed measured entry: "+directCase);
    }
    // K-04: explicit handle controls, independent of shared cache deletion.
    var directControlDir=Path.Combine(root,"direct-handle-controls");
    Directory.CreateDirectory(directControlDir);
    var directRo=Path.Combine(directControlDir,"readonly.log");
    var directHeld=Path.Combine(directControlDir,"locked.log");
    var directHardSource=Path.Combine(root,"direct-hardlink-source.bin");
    var directHardAlias=Path.Combine(directControlDir,"hardlink.log");
    File.WriteAllText(directRo,"readonly"); File.WriteAllText(directHeld,"locked");
    File.WriteAllText(directHardSource,"source");
    using (var directHardProc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
      "/d /c mklink /H \""+directHardAlias+"\" \""+directHardSource+"\"") { UseShellExecute=false, CreateNoWindow=true })) {
      directHardProc.WaitForExit();
      Check(directHardProc.ExitCode==0 && File.Exists(directHardAlias),"K-04 direct hardlink fixture created");
    }
    File.SetAttributes(directRo,File.GetAttributes(directRo)|FileAttributes.ReadOnly);
    try {
      using (var directHeldHandle=new FileStream(directHeld,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)) {
        var directHandleResult=new Cleaner().Clean(new CleanTarget { Key="fixture", Files=()=>new[]{new FileInfo(directRo),new FileInfo(directHeld),new FileInfo(directHardAlias)} });
        Check(directHandleResult.State==ItemState.Partial && directHandleResult.Locked==3 && directHandleResult.Freed==0,
          "K-04 direct read-only, locked and hardlinked files report partial with zero removed bytes");
        Check(File.Exists(directRo) && (File.GetAttributes(directRo)&FileAttributes.ReadOnly)!=0 &&
          File.ReadAllText(directRo)=="readonly" && File.Exists(directHeld) && File.Exists(directHardAlias) &&
          File.ReadAllText(directHardAlias)=="source" && File.ReadAllText(directHardSource)=="source",
          "K-04 direct handle refusals preserve exact synthetic files and attributes");
      }
      Check(File.ReadAllText(directHeld)=="locked","K-04 direct locked file bytes preserved");
    } finally { if (File.Exists(directRo)) File.SetAttributes(directRo,File.GetAttributes(directRo)&~FileAttributes.ReadOnly); }
    var directTimestamp=Path.Combine(directControlDir,"restored-time.log");
    File.WriteAllText(directTimestamp,"before");
    File.SetLastWriteTimeUtc(directTimestamp,new DateTime(2024,1,2,3,4,5,DateTimeKind.Utc));
    var originalWrite=File.GetLastWriteTimeUtc(directTimestamp);
    bool restoredTimestamp=false;
    var restoredTimeResult=new Cleaner().Clean(new CleanTarget { Key="fixture", Files=()=>new[]{new FileInfo(directTimestamp)},
      Before=()=> {
        File.WriteAllText(directTimestamp,"newest");
        File.SetLastWriteTimeUtc(directTimestamp,originalWrite);
        restoredTimestamp=File.GetLastWriteTimeUtc(directTimestamp)==originalWrite && new FileInfo(directTimestamp).Length==6;
      } });
    Check(restoredTimestamp,"K-04 changed direct file fixture has original length and last-write timestamp");
    Check(restoredTimeResult.State==ItemState.Partial && restoredTimeResult.Freed==0 &&
      File.Exists(directTimestamp) && File.ReadAllText(directTimestamp)=="newest",
      "K-04 direct handle refuses changed file even when length and last-write timestamp restored");
    // K-04 folder provider: preparation must not authorize newly discovered roots.
    foreach (var folderCase in new[]{"replace","missing","late","redirect"})
    {
      var folderScope=Path.Combine(root,"folder-action-"+folderCase);
      var folderParent=Path.Combine(folderScope,"parent");
      var folderTarget=Path.Combine(folderParent,"Cache");
      var folderMoved=Path.Combine(folderScope,"original");
      var folderLate=Path.Combine(folderScope,"late");
      var folderOutside=Path.Combine(folderScope,"outside");
      Directory.CreateDirectory(folderTarget);
      File.WriteAllText(Path.Combine(folderTarget,"target.bin"),"before");
      bool junctionCreated=false;
      var folderAction=new CleanTarget { Key="fixture",
        Folders=()=>folderCase=="late" && Directory.Exists(folderLate) ? new[]{folderTarget,folderLate} : new[]{folderTarget},
        Before=()=> {
          if (folderCase=="replace") {
            Directory.Move(folderTarget,folderMoved); Directory.CreateDirectory(folderTarget);
            File.WriteAllText(Path.Combine(folderTarget,"target.bin"),"newest");
          }
          if (folderCase=="missing") Directory.Move(folderTarget,folderMoved);
          if (folderCase=="late") { Directory.CreateDirectory(folderLate); File.WriteAllText(Path.Combine(folderLate,"late.bin"),"newest"); }
          if (folderCase=="redirect") {
            Directory.Move(folderParent,folderMoved);
            Directory.CreateDirectory(Path.Combine(folderOutside,"Cache"));
            File.WriteAllText(Path.Combine(folderOutside,"Cache","target.bin"),"newest");
            using(var folderLinkProc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
              "/d /c mklink /J \""+folderParent+"\" \""+folderOutside+"\"") {UseShellExecute=false,CreateNoWindow=true})) {
              folderLinkProc.WaitForExit();
              junctionCreated=folderLinkProc.ExitCode==0 && Directory.Exists(folderParent) && (File.GetAttributes(folderParent)&FileAttributes.ReparsePoint)!=0;
            }
          }
        }
      };
      try {
        var folderResult=new Cleaner().Clean(folderAction);
        if (folderCase=="late") {
          Check(Directory.Exists(folderTarget) && !File.Exists(Path.Combine(folderTarget,"target.bin")) &&
            File.Exists(Path.Combine(folderLate,"late.bin")) && File.ReadAllText(Path.Combine(folderLate,"late.bin"))=="newest" &&
            folderResult.Freed==6,"K-04 folder action cleans measured root only and preserves late provider root");
        } else {
          var originalMarker=Path.Combine(folderMoved,folderCase=="redirect"?"Cache":"", "target.bin");
          var candidateMarker=folderCase=="redirect"?Path.Combine(folderOutside,"Cache","target.bin"):Path.Combine(folderTarget,"target.bin");
          if (folderCase=="redirect") Check(junctionCreated,"K-04 folder ancestor substitution junction fixture created");
          Check(folderResult.State==ItemState.Partial && folderResult.Freed==0 &&
            File.Exists(originalMarker) && File.ReadAllText(originalMarker)=="before" &&
            (folderCase=="missing" || (File.Exists(candidateMarker) && File.ReadAllText(candidateMarker)=="newest")),
            "K-04 folder action refuses changed measured root: "+folderCase);
        }
      } finally {
        if (junctionCreated && Directory.Exists(folderParent)) Directory.Delete(folderParent,false);
      }
    }
    // K-04 within-root actions: the root ID alone does not authorize changed children.
    foreach (var childCase in new[]{"replace","missing","late-file","late-dir","replace-dir","same-time"})
    {
      var childScope=Path.Combine(root,"folder-child-"+childCase);
      var childRoot=Path.Combine(childScope,"Cache");
      var childSub=Path.Combine(childRoot,"nested");
      var childOriginal=Path.Combine(childSub,"target.bin");
      var childMoved=Path.Combine(childScope,"original");
      var childLate=Path.Combine(childRoot,"late");
      Directory.CreateDirectory(childSub);
      File.WriteAllText(childOriginal,"before");
      File.SetLastWriteTimeUtc(childOriginal,new DateTime(2024,1,2,3,4,5,DateTimeKind.Utc));
      var childWrite=File.GetLastWriteTimeUtc(childOriginal);
      var childAction=new CleanTarget { Key="fixture", Folders=()=>new[]{childRoot},
        Before=()=> {
          if (childCase=="replace") { File.Move(childOriginal,childMoved); File.WriteAllText(childOriginal,"newest"); }
          if (childCase=="missing") File.Move(childOriginal,childMoved);
          if (childCase=="late-file") File.WriteAllText(Path.Combine(childRoot,"late.bin"),"newest");
          if (childCase=="late-dir") { Directory.CreateDirectory(childLate); File.WriteAllText(Path.Combine(childLate,"late.bin"),"newest"); }
          if (childCase=="replace-dir") { Directory.Move(childSub,childMoved); Directory.CreateDirectory(childSub); File.WriteAllText(childOriginal,"newest"); }
          if (childCase=="same-time") { File.WriteAllText(childOriginal,"newest"); File.SetLastWriteTimeUtc(childOriginal,childWrite); }
        }
      };
      var childResult=new Cleaner().Clean(childAction);
      if (childCase=="late-file" || childCase=="late-dir")
      {
        var marker=childCase=="late-file"?Path.Combine(childRoot,"late.bin"):Path.Combine(childLate,"late.bin");
        Check(!File.Exists(childOriginal) && !Directory.Exists(childSub) && File.Exists(marker) &&
          File.ReadAllText(marker)=="newest" && childResult.Freed==6,
          "K-04 folder child snapshot preserves late entry: "+childCase);
      }
      else
      {
        string original=childCase=="replace-dir"?Path.Combine(childMoved,"target.bin"):childMoved;
        Check(childResult.State==ItemState.Partial && childResult.Freed==0 &&
          (childCase=="missing" || (File.Exists(childOriginal)&&File.ReadAllText(childOriginal)=="newest")) &&
          (childCase=="same-time" || (File.Exists(original)&&File.ReadAllText(original)=="before")) &&
          Directory.Exists(childRoot),
          "K-04 folder child snapshot refuses changed entry: "+childCase);
      }
    }
    var deferRoot=Path.Combine(root,"old-locked-temp");
    Directory.CreateDirectory(deferRoot);
    var deferFile=Path.Combine(deferRoot,"locked.tmp");
    File.WriteAllText(deferFile,"old locked");
    File.SetLastWriteTimeUtc(deferFile,DateTime.UtcNow.AddDays(-3));
    using (var deferHeld=new FileStream(deferFile,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
      var deferResult=new Cleaner { RemoveLockedAtRestart=true }.Clean(new CleanTarget { Key="usertemp", Folders=()=>new[]{deferRoot} });
      Check(deferResult.State==ItemState.Partial && deferResult.Scheduled==0 && deferResult.Freed==0 &&
        File.Exists(deferFile),"K-04 locked old temp is not queued for unverified restart deletion");
    }
    Check(File.ReadAllText(deferFile)=="old locked","K-04 locked old temp content retained for later rescan");
    // K-04 target-wide capture budget: never act on a partially captured target.
    foreach (var budgetCase in new[]{"exact","aggregate","single"})
    {
      var budgetScope=Path.Combine(root,"cleaner-budget-"+budgetCase);
      var budgetOne=Path.Combine(budgetScope,"one");
      var budgetTwo=Path.Combine(budgetScope,"two");
      Directory.CreateDirectory(budgetOne); Directory.CreateDirectory(budgetTwo);
      var budgetA=Path.Combine(budgetOne,"a.bin");
      var budgetB=Path.Combine(budgetOne,"b.bin");
      var budgetC=Path.Combine(budgetTwo,"c.bin");
      var budgetD=Path.Combine(budgetTwo,"d.bin");
      File.WriteAllText(budgetA,"one"); File.WriteAllText(budgetB,"two");
      File.WriteAllText(budgetC,"three"); File.WriteAllText(budgetD,"four");
      int budgetPrepare=0,budgetCustom=0;
      var budgetCleaner=new Cleaner { FolderEntryBudget=budgetCase=="single"?1:budgetCase=="aggregate"?3:2 };
      var budgetResult=budgetCleaner.Clean(new CleanTarget { Key="fixture",
        Folders=()=>budgetCase=="aggregate"?new[]{budgetOne,budgetTwo}:new[]{budgetOne},
        Before=()=>budgetPrepare++,Custom=()=>budgetCustom++ });
      if (budgetCase=="exact")
        Check(budgetResult.State==ItemState.Done && budgetResult.Freed==6 && budgetPrepare==1 && budgetCustom==1 &&
          !File.Exists(budgetA) && !File.Exists(budgetB) && File.Exists(budgetC) && File.Exists(budgetD),
          "K-04 exact folder capture budget succeeds");
      else
        Check(budgetResult.State==ItemState.Partial && budgetResult.Freed==0 && budgetPrepare==0 && budgetCustom==0 &&
          File.Exists(budgetA) && File.ReadAllText(budgetA)=="one" && File.Exists(budgetB) && File.ReadAllText(budgetB)=="two" &&
          File.Exists(budgetC) && File.ReadAllText(budgetC)=="three" && File.Exists(budgetD) && File.ReadAllText(budgetD)=="four",
          "K-04 incomplete folder budget prevents all target preparation and actions: "+budgetCase);
    }
    var hashCancelPath=Path.Combine(root,"hash-cancel.bin");
    File.WriteAllBytes(hashCancelPath,new byte[256*1024]);
    int hashChecks=0;
    FileOps.CacheItem interruptedItem;
    Check(!FileOps.TryReadDirectItem(hashCancelPath,out interruptedItem,true,()=>++hashChecks>=3) &&
      hashChecks>=3 && File.Exists(hashCancelPath),"K-04 cancellation interrupts direct fingerprint capture");
    FileOps.CacheItem knownItem;
    Check(FileOps.TryReadDirectItem(hashCancelPath,out knownItem,true),"K-04 uninterrupted direct fingerprint control");
    hashChecks=0;
    Check(!FileOps.DeleteDirectItem(knownItem,()=>++hashChecks>=3) && hashChecks>=3 &&
      File.Exists(hashCancelPath) && new FileInfo(hashCancelPath).Length==256*1024,
      "K-04 cancellation during exclusive fingerprint prevents deletion");
    // K-04 overlapping folder providers: one logical scope, all declared roots retained.
    foreach (var overlapCase in new[]{"parent-first","child-first","exact-budget"})
    {
      var overlapScope=Path.Combine(root,"cleaner-overlap-"+overlapCase);
      var overlapParent=Path.Combine(overlapScope,"Cache");
      var overlapMid=Path.Combine(overlapParent,"profiles");
      var overlapChild=Path.Combine(overlapMid,"nested");
      var overlapSibling=Path.Combine(overlapScope,"Cache2");
      Directory.CreateDirectory(overlapChild); Directory.CreateDirectory(overlapSibling);
      var overlapA=Path.Combine(overlapParent,"a.bin");
      var overlapB=Path.Combine(overlapChild,"b.bin");
      var overlapC=Path.Combine(overlapSibling,"c.bin");
      File.WriteAllText(overlapA,"one"); File.WriteAllText(overlapB,"two"); File.WriteAllText(overlapC,"three");
      var overlapTarget=new CleanTarget { Key="fixture", Folders=()=>overlapCase=="child-first"?
        new[]{overlapChild,overlapSibling,overlapParent,overlapChild+Path.DirectorySeparatorChar}:
        new[]{overlapParent,overlapChild,overlapSibling,overlapParent+Path.DirectorySeparatorChar} };
      var overlapCleaner=new Cleaner { FolderEntryBudget=overlapCase=="exact-budget"?5:100 };
      Check(overlapCleaner.Measure(overlapTarget)==11,"K-04 overlapping root measurement counts unique bytes: "+overlapCase);
      var overlapResult=overlapCleaner.Clean(overlapTarget);
      Check(overlapResult.State==ItemState.Done && overlapResult.Freed==11 &&
        Directory.Exists(overlapParent) && Directory.Exists(overlapMid) && Directory.Exists(overlapChild) &&
        Directory.Exists(overlapSibling) && !File.Exists(overlapA) && !File.Exists(overlapB) && !File.Exists(overlapC),
        "K-04 overlapping roots clean once and retain declared roots: "+overlapCase);
    }
    // K-04 standard Cleaner browser provider must not discover redirected folders.
    var browserLocal=Path.Combine(root,"cleaner-browser-local");
    var browserChrome=Path.Combine(browserLocal,@"Google\Chrome\User Data");
    var browserEdge=Path.Combine(browserLocal,@"Microsoft\Edge\User Data");
    var browserFirefox=Path.Combine(browserLocal,@"Mozilla\Firefox\Profiles");
    var browserOpera=Path.Combine(browserLocal,@"Opera Software\Opera Stable\Cache");
    var browserGood=new[]{Path.Combine(browserChrome,"Default","Cache"),Path.Combine(browserChrome,"Default","Code Cache"),
      Path.Combine(browserChrome,"Default","GPUCache"),Path.Combine(browserChrome,"ShaderCache"),
      Path.Combine(browserChrome,"GrShaderCache"),Path.Combine(browserFirefox,"good","cache2")};
    foreach(var browserGoodDir in browserGood) Directory.CreateDirectory(browserGoodDir);
    var browserOutside=Path.Combine(root,"cleaner-browser-outside");
    var browserAliases=new[]{browserEdge,Path.Combine(browserChrome,"Redirected"),Path.Combine(browserChrome,"Leaf","Cache"),
      Path.Combine(browserFirefox,"redirected"),browserOpera};
    var browserRedirected=new List<string>();
    try {
      for(int browserIndex=0;browserIndex<browserAliases.Length;browserIndex++){
        var browserAlias=browserAliases[browserIndex];
        var browserDest=Path.Combine(browserOutside,browserIndex.ToString());
        Directory.CreateDirectory(Path.Combine(browserDest,"Default","Cache"));
        Directory.CreateDirectory(Path.Combine(browserDest,"Cache"));
        Directory.CreateDirectory(Path.Combine(browserDest,"cache2"));
        Directory.CreateDirectory(Path.GetDirectoryName(browserAlias));
        using(var browserProc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
          "/d /c mklink /J \""+browserAlias+"\" \""+browserDest+"\"") {UseShellExecute=false,CreateNoWindow=true})){
          browserProc.WaitForExit();
          bool browserMade=browserProc.ExitCode==0 && Directory.Exists(browserAlias) &&
            (File.GetAttributes(browserAlias)&FileAttributes.ReparsePoint)!=0;
          Check(browserMade,"K-04 standard browser discovery junction fixture "+browserIndex);
          if(browserMade) browserRedirected.Add(browserAlias);
        }
      }
      var browserFound=Cleaner.BrowserCachesAt(browserLocal).ToList();
      Check(browserGood.All(x=>browserFound.Contains(x)),"K-04 ordinary standard browser cache names retained");
      for(int browserIndex=0;browserIndex<browserAliases.Length;browserIndex++){
        var browserAlias=browserAliases[browserIndex];
        Check(!browserFound.Any(x=>StringComparer.OrdinalIgnoreCase.Equals(x,browserAlias) ||
          x.StartsWith(browserAlias+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)),
          "K-04 standard browser discovery refuses redirected root/profile/leaf "+browserIndex);
      }
    } finally {
      foreach(var browserAlias in browserRedirected) Directory.Delete(browserAlias,false);
    }
    // K-04 MemoryDumps provider must not traverse redirected Windows/report roots.
    var dumpWin=Path.Combine(root,"cleaner-dump-windows");
    var dumpLkr=Path.Combine(dumpWin,"LiveKernelReports");
    var dumpNested=Path.Combine(dumpLkr,"nested");
    Directory.CreateDirectory(dumpNested);
    var dumpGood=new[]{Path.Combine(dumpWin,"MEMORY.DMP"),Path.Combine(dumpLkr,"one.dmp"),Path.Combine(dumpNested,"two.DMP")};
    foreach(var dumpGoodFile in dumpGood) File.WriteAllText(dumpGoodFile,"fixture");
    var dumpIgnored=Path.Combine(dumpNested,"keep.txt");
    File.WriteAllText(dumpIgnored,"keep");
    var dumpOutside=Path.Combine(root,"cleaner-dump-outside");
    Directory.CreateDirectory(dumpOutside);
    File.WriteAllText(Path.Combine(dumpOutside,"outside.dmp"),"outside");
    var dumpAlias=Path.Combine(dumpLkr,"Redirected");
    var dumpWinAlias=Path.Combine(root,"cleaner-dump-windows-alias");
    var dumpLinks=new List<string>();
    try {
      foreach(var dumpPair in new[]{Tuple.Create(dumpAlias,dumpOutside),Tuple.Create(dumpWinAlias,dumpWin)}) {
        using(var dumpProc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
          "/d /c mklink /J \""+dumpPair.Item1+"\" \""+dumpPair.Item2+"\"") {UseShellExecute=false,CreateNoWindow=true})) {
          dumpProc.WaitForExit();
          bool dumpMade=dumpProc.ExitCode==0 && Directory.Exists(dumpPair.Item1) &&
            (File.GetAttributes(dumpPair.Item1)&FileAttributes.ReparsePoint)!=0;
          Check(dumpMade,"K-04 memory dumps junction fixture "+Path.GetFileName(dumpPair.Item1));
          if(dumpMade) dumpLinks.Add(dumpPair.Item1);
        }
      }
      var dumpFound=Cleaner.MemoryDumpsAt(dumpWin).Select(f=>f.FullName).ToList();
      Check(dumpGood.All(x=>dumpFound.Contains(x)) && !dumpFound.Contains(dumpIgnored),"K-04 memory dumps ordinary names and nesting retained");
      Check(!dumpFound.Any(x=>x.StartsWith(dumpAlias+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)),
        "K-04 memory dumps discovery refuses redirected report subtree");
      Check(!Cleaner.MemoryDumpsAt(dumpWinAlias).Any(),"K-04 memory dumps discovery refuses redirected Windows ancestor");
    } finally {
      foreach(var dumpLink in dumpLinks) Directory.Delete(dumpLink,false);
    }
    // Budget must cover examined entries, including non-dump files, and fail closed.
    var dumpBudgetWin=Path.Combine(root,"cleaner-dump-budget");
    var dumpBudgetLkr=Path.Combine(dumpBudgetWin,"LiveKernelReports");
    Directory.CreateDirectory(dumpBudgetLkr);
    var dumpBudgetA=Path.Combine(dumpBudgetWin,"MEMORY.DMP");
    var dumpBudgetB=Path.Combine(dumpBudgetLkr,"report.dmp");
    var dumpBudgetC=Path.Combine(dumpBudgetLkr,"keep.txt");
    File.WriteAllText(dumpBudgetA,"one"); File.WriteAllText(dumpBudgetB,"two"); File.WriteAllText(dumpBudgetC,"keep");
    Check(Cleaner.MemoryDumpsAt(dumpBudgetWin,2).Count()==2,"K-04 memory dumps exact examined-entry budget control");
    var dumpBudgetResult=new Cleaner().Clean(new CleanTarget {Key="fixture",Files=()=>Cleaner.MemoryDumpsAt(dumpBudgetWin,1)});
    Check(dumpBudgetResult.State==ItemState.Partial && dumpBudgetResult.Freed==0 &&
      File.Exists(dumpBudgetA) && File.Exists(dumpBudgetB) && File.Exists(dumpBudgetC),
      "K-04 incomplete memory dumps discovery prevents all direct actions");
    // K-04 SafeFiles (thumbnail/old-log providers) must reject redirected
    // directories and guarded file leaves before offering candidates.
    var safeWin=Path.Combine(root,"cleaner-safe-files");
    var safeCbs=Path.Combine(safeWin,"Logs","CBS");
    var safeExplorer=Path.Combine(safeWin,"Explorer");
    var safeOutside=Path.Combine(root,"cleaner-safe-outside");
    Directory.CreateDirectory(safeCbs); Directory.CreateDirectory(safeExplorer); Directory.CreateDirectory(safeOutside);
    var safeOld=Path.Combine(safeCbs,"old.log");
    var safeFresh=Path.Combine(safeCbs,"fresh.log");
    var safeCab=Path.Combine(safeCbs,"CbsPersist_old.cab");
    var safeThumb=Path.Combine(safeExplorer,"thumbcache_32.db");
    var safeSystem=Path.Combine(safeExplorer,"thumbcache_64.db");
    var safeIgnored=Path.Combine(safeExplorer,"other.db");
    foreach(var safePath in new[]{safeOld,safeFresh,safeCab,safeThumb,safeSystem,safeIgnored})
      File.WriteAllText(safePath,"fixture");
    File.SetLastWriteTime(safeOld,DateTime.Now.AddDays(-9));
    File.SetLastWriteTime(safeCab,DateTime.Now.AddDays(-9));
    File.SetAttributes(safeSystem,File.GetAttributes(safeSystem)|FileAttributes.System);
    var safeOutsideLog=Path.Combine(safeOutside,"outside.log");
    File.WriteAllText(safeOutsideLog,"outside");
    File.SetLastWriteTime(safeOutsideLog,DateTime.Now.AddDays(-9));
    var safeAlias=Path.Combine(safeWin,"Logs","DISM");
    var safeAncestor=Path.Combine(root,"cleaner-safe-ancestor");
    var safeLinks=new List<string>();
    try {
      foreach(var safePair in new[]{Tuple.Create(safeAlias,safeOutside),Tuple.Create(safeAncestor,safeWin)}) {
        using(var safeProc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
          "/d /c mklink /J \""+safePair.Item1+"\" \""+safePair.Item2+"\"") {UseShellExecute=false,CreateNoWindow=true})){
          safeProc.WaitForExit();
          bool safeMade=safeProc.ExitCode==0 && Directory.Exists(safePair.Item1) &&
            (File.GetAttributes(safePair.Item1)&FileAttributes.ReparsePoint)!=0;
          Check(safeMade,"K-04 SafeFiles junction fixture "+Path.GetFileName(safePair.Item1));
          if(safeMade) safeLinks.Add(safePair.Item1);
        }
      }
      var safeThumbs=Cleaner.SafeFiles(safeExplorer,"thumbcache_*.db").Select(f=>f.FullName).ToList();
      Check(safeThumbs.Contains(safeThumb) && !safeThumbs.Contains(safeIgnored),"K-04 SafeFiles thumbnail pattern control");
      Check(!safeThumbs.Contains(safeSystem),"K-04 SafeFiles rejects guarded system file leaf");
      Check(!Cleaner.SafeFiles(safeAlias,"*.log").Any(),"K-04 SafeFiles refuses redirected directory");
      Check(!Cleaner.SafeFiles(Path.Combine(safeAncestor,"Logs","CBS"),"*.log").Any(),
        "K-04 SafeFiles refuses redirected directory ancestor");
      var safeLogs=Cleaner.OldLogsAt(safeWin).Select(f=>f.FullName).ToList();
      Check(safeLogs.Contains(safeOld) && safeLogs.Contains(safeCab) && !safeLogs.Contains(safeFresh),
        "K-04 OldLogs retains ordinary age and pattern controls");
      Check(!safeLogs.Any(x=>x.StartsWith(safeAlias+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)),
        "K-04 OldLogs provider refuses redirected log directory");
    } finally {
      foreach(var safeLink in safeLinks) Directory.Delete(safeLink,false);
      File.SetAttributes(safeSystem,File.GetAttributes(safeSystem)&~FileAttributes.System);
    }
    // K-04 old-log age must be rechecked on the verified direct snapshot,
    // not just the FileInfo returned by discovery.
    foreach(var ageCase in new[]{"measure","before-capture","after-capture"})
    {
      var ageWin=Path.Combine(root,"cleaner-log-age-"+ageCase);
      var ageCbs=Path.Combine(ageWin,"Logs","CBS");
      Directory.CreateDirectory(ageCbs);
      var ageOld=Path.Combine(ageCbs,"old.log");
      var ageChanged=Path.Combine(ageCbs,"changed.log");
      File.WriteAllText(ageOld,"old"); File.WriteAllText(ageChanged,"keep");
      File.SetLastWriteTimeUtc(ageOld,DateTime.UtcNow.AddDays(-9));
      File.SetLastWriteTimeUtc(ageChanged,DateTime.UtcNow.AddDays(-9));
      int ageCalls=0;
      var ageTarget=new CleanTarget {Key="logs",Files=()=> {
        var ageOffered=Cleaner.OldLogsAt(ageWin).ToList();
        if(++ageCalls==1 && ageCase!="after-capture")
          File.SetLastWriteTimeUtc(ageChanged,DateTime.UtcNow);
        return ageOffered;
      },Before=()=> {
        if(ageCase=="after-capture") File.SetLastWriteTimeUtc(ageChanged,DateTime.UtcNow);
      }};
      if(ageCase=="measure")
        Check(new Cleaner().Measure(ageTarget)==3 && File.ReadAllText(ageChanged)=="keep" && File.Exists(ageOld),
          "K-04 old log measure rechecks age after discovery");
      else {
        var ageResult=new Cleaner().Clean(ageTarget);
        Check(ageResult.State==(ageCase=="after-capture"?ItemState.Partial:ItemState.Done) &&
          ageResult.Freed==3 && !File.Exists(ageOld) && File.Exists(ageChanged) &&
          File.ReadAllText(ageChanged)=="keep",
          "K-04 old log cleanup preserves refreshed log: "+ageCase);
      }
    }
    // K-04 provider enumeration exceptions must never authorize partial
    // captures, target preparation, custom cleanup, or teardown.
    foreach(var providerCase in new[]{"complete","direct","folder","mixed","custom-size"})
    {
      var providerRoot=Path.Combine(root,"cleaner-provider-"+providerCase);
      var providerFolder=Path.Combine(providerRoot,"Cache");
      Directory.CreateDirectory(providerFolder);
      var providerFolderFile=Path.Combine(providerFolder,"folder.bin");
      var providerDirect=Path.Combine(providerRoot,"direct.bin");
      File.WriteAllText(providerFolderFile,"folder"); File.WriteAllText(providerDirect,"direct");
      int providerBefore=0,providerCustom=0,providerAfter=0;
      var providerTarget=new CleanTarget {Key="fixture",
        Folders=()=>providerCase=="folder"?IncompleteProvider(providerFolder):new[]{providerFolder},
        Files=()=>providerCase=="direct" || providerCase=="mixed"?
          IncompleteProvider(new FileInfo(providerDirect)):new[]{new FileInfo(providerDirect)},
        CustomSize=()=> { if(providerCase=="custom-size") throw new IOException("fixture custom size failure"); return 0; },
        Before=()=>providerBefore++,Custom=()=>providerCustom++,After=()=>providerAfter++};
      if(providerCase=="direct") providerTarget.Folders=null;
      var providerResult=new Cleaner().Clean(providerTarget);
      if(providerCase=="complete")
        Check(providerResult.State==ItemState.Done && providerResult.Freed==12 && providerBefore==1 &&
          providerCustom==1 && providerAfter==1 && !File.Exists(providerFolderFile) && !File.Exists(providerDirect),
          "K-04 complete provider action control");
      else
        Check(providerResult.State==ItemState.Partial && providerResult.Freed==0 &&
          providerResult.Notes.Contains("note_capture_failed") && providerBefore==0 && providerCustom==0 && providerAfter==0 &&
          File.Exists(providerFolderFile) && File.ReadAllText(providerFolderFile)=="folder" &&
          File.Exists(providerDirect) && File.ReadAllText(providerDirect)=="direct",
          "K-04 incomplete provider prevents all target actions: "+providerCase);
    }
    // K-04 safety guard failure is not permission to clean.
    // No actual registry access or Windows Update service operations.
    foreach(var guardCase in new[]{"clear","pending","registry-error","guard-error"})
    {
      var guardRoot=Path.Combine(root,"cleaner-guard-"+guardCase);
      Directory.CreateDirectory(guardRoot);
      var guardFile=Path.Combine(guardRoot,"keep.bin");
      File.WriteAllText(guardFile,"keep");
      int guardQueries=0,guardProviders=0,guardBefore=0,guardCustom=0,guardAfter=0;
      var guardTarget=new CleanTarget {Key="fixture",
        Guard=()=> {
          if(guardCase=="guard-error") throw new IOException("fixture guard failure");
          return Cleaner.UpdatePendingGuardAt(key=> {
            guardQueries++;
            if(guardCase=="registry-error" && guardQueries==2) throw new UnauthorizedAccessException();
            return guardCase=="pending" && key.EndsWith(@"Services\Pending",StringComparison.Ordinal);
          });
        },
        Folders=()=> { guardProviders++; return new[]{guardRoot}; },
        Before=()=>guardBefore++,Custom=()=>guardCustom++,After=()=>guardAfter++};
      var guardResult=new Cleaner().Clean(guardTarget);
      if(guardCase=="clear")
        Check(guardResult.State==ItemState.Done && guardResult.Freed==4 && !File.Exists(guardFile) &&
          guardQueries==6 && guardProviders==2 && guardBefore==1 && guardCustom==1 && guardAfter==1,
          "K-04 clear update safety guard permits ordinary fixture control");
      else
        Check(guardResult.State==ItemState.Skipped && guardResult.Freed==0 &&
          guardResult.Notes.Contains(guardCase=="pending"?"note_wu_pending":"note_guard_failed") &&
          guardProviders==0 && guardBefore==0 && guardCustom==0 && guardAfter==0 &&
          File.Exists(guardFile) && File.ReadAllText(guardFile)=="keep",
          "K-04 safety guard prevents all actions: "+guardCase);
    }
    // K-04 update/safety state may change while a real snapshot is measured.
    foreach(var guardLateCase in new[]{"pending","registry-error","guard-error","cancel"})
    {
      var guardLateRoot=Path.Combine(root,"cleaner-guard-late-"+guardLateCase);
      Directory.CreateDirectory(guardLateRoot);
      var guardLateFile=Path.Combine(guardLateRoot,"keep.bin");
      File.WriteAllText(guardLateFile,"keep");
      var guardLateCleaner=new Cleaner();
      int guardLateChecks=0,guardLateProviders=0,guardLateBefore=0,guardLateCustom=0,guardLateAfter=0;
      var guardLateTarget=new CleanTarget {Key="fixture",
        Guard=()=> {
          guardLateChecks++;
          if(guardLateChecks==1) return null;
          if(guardLateCase=="guard-error") throw new IOException("fixture guard failure after capture");
          if(guardLateCase=="cancel"){ guardLateCleaner.Cancel=true; return null; }
          return Cleaner.UpdatePendingGuardAt(key=> {
            if(guardLateCase=="registry-error") throw new UnauthorizedAccessException();
            return key.EndsWith(@"Services\Pending",StringComparison.Ordinal);
          });
        },
        Folders=()=> { guardLateProviders++; return new[]{guardLateRoot}; },
        Before=()=>guardLateBefore++,Custom=()=>guardLateCustom++,After=()=>guardLateAfter++};
      var guardLateResult=guardLateCleaner.Clean(guardLateTarget);
      Check(guardLateResult.State==ItemState.Skipped && guardLateResult.Freed==0 &&
        (guardLateCase=="cancel" || guardLateResult.Notes.Contains(guardLateCase=="pending"?"note_wu_pending":"note_guard_failed")) &&
        guardLateChecks==2 && guardLateProviders==1 && guardLateBefore==0 && guardLateCustom==0 && guardLateAfter==0 &&
        File.Exists(guardLateFile) && File.ReadAllText(guardLateFile)=="keep",
        "K-04 guard rechecked after capture before any action: "+guardLateCase);
    }
    // K-04 a prerequisite preparation failure is not an independent
    // custom cleanup failure: no subsequent destructive steps may start.
    foreach(var prepCase in new[]{"complete","clean-exception","io-exception","size-change"})
    {
      var prepRoot=Path.Combine(root,"cleaner-prep-"+prepCase);
      var prepFolder=Path.Combine(prepRoot,"Cache");
      Directory.CreateDirectory(prepFolder);
      var prepFolderFile=Path.Combine(prepFolder,"folder.bin");
      var prepDirect=Path.Combine(prepRoot,"direct.bin");
      File.WriteAllText(prepFolderFile,"folder"); File.WriteAllText(prepDirect,"direct");
      int prepBefore=0,prepCustom=0,prepAfter=0;
      bool prepState=false;
      long prepEstimate=prepCase=="size-change"?100:0;
      var prepTarget=new CleanTarget {Key="fixture",Folders=()=>new[]{prepFolder},Files=()=>new[]{new FileInfo(prepDirect)},
        CustomSize=()=>prepEstimate,
        Before=()=> {
          prepBefore++; prepState=true;
          if(prepCase=="clean-exception") throw new CleanException("err_access");
          if(prepCase=="io-exception") throw new UnauthorizedAccessException();
          if(prepCase=="size-change"){ prepEstimate=0; throw new UnauthorizedAccessException(); }
        },
        Custom=()=>prepCustom++,After=()=> {prepAfter++;prepState=false;}};
      var prepResult=new Cleaner().Clean(prepTarget);
      if(prepCase=="complete")
        Check(prepResult.State==ItemState.Done && prepResult.Freed==12 &&
          prepBefore==1 && prepCustom==1 && prepAfter==1 && !prepState &&
          !File.Exists(prepFolderFile) && !File.Exists(prepDirect),"K-04 successful preparation and teardown control");
      else
        Check(prepResult.State==ItemState.Partial && prepResult.Freed==0 &&
          prepResult.Notes.Contains("err_access") && prepBefore==1 && prepCustom==0 && prepAfter==1 && !prepState &&
          File.Exists(prepFolderFile) && File.ReadAllText(prepFolderFile)=="folder" &&
          File.Exists(prepDirect) && File.ReadAllText(prepDirect)=="direct",
          "K-04 failed preparation prevents subsequent actions and still tears down: "+prepCase);
    }
    // --- cancellation: never start new destructive operations after Stop.
    var abortDir=Path.Combine(root,"abort"); Directory.CreateDirectory(abortDir);
    var abortFile=Path.Combine(abortDir,"a.txt"); File.WriteAllText(abortFile,"keep");
    var abortCleaner=new Cleaner { Cancel=true };
    int beforeCalls=0, customCalls=0, afterCalls=0;
    var abortResult=abortCleaner.Clean(new CleanTarget { Key="fixture", Before=()=>beforeCalls++, Custom=()=>customCalls++, After=()=>afterCalls++, Files=()=>new[]{new FileInfo(abortFile)} });
    Check(beforeCalls==0 && customCalls==0 && afterCalls==0 && File.Exists(abortFile) && abortResult.Freed==0 && abortResult.State!=ItemState.Done, "pre-cancelled target performs no work");
    var stopDir=Path.Combine(root,"stop-mid"); Directory.CreateDirectory(stopDir);
    var stopFile=Path.Combine(stopDir,"keep.txt"); File.WriteAllText(stopFile,"0123456789");
    var direct=Path.Combine(root,"direct.txt"); File.WriteAllText(direct,"1234");
    var stopCleaner=new Cleaner();
    int customAfterStop=0, cleanupAfterStop=0;
    var stopped=stopCleaner.Clean(new CleanTarget { Key="fixture", Before=()=>stopCleaner.Cancel=true, Custom=()=>customAfterStop++, After=()=>cleanupAfterStop++, Folders=()=>new[]{stopDir}, Files=()=>new[]{new FileInfo(direct)} });
    Check(customAfterStop==0 && File.Exists(stopFile) && File.Exists(direct), "mid-target cancellation skips custom and file removal");
    Check(cleanupAfterStop==1, "started preparation still receives teardown on cancellation");
    Check(stopped.State!=ItemState.Done && stopped.Freed==0, "cancelled target reports no reclaimed bytes when nothing was removed");
    // --- update tags
    Check(Updater.ParseTag("v3.1.0")==new Version(3,1,0) && Updater.ParseTag("3.2")==new Version(3,2) && Updater.ParseTag("v4")==new Version(4,0) && Updater.ParseTag("abc")==null, "release tag parsing");
    Check(Updater.ParseTag("v4.1.2")>AppInfo.ParsedVersion && !(Updater.ParseTag("v4.1.1")>AppInfo.ParsedVersion) && !(Updater.ParseTag("v3.2.0")>AppInfo.ParsedVersion), "version compare");
    { var b=Support.Body("Problem report","It crashed",true,300); Check(b.Contains("It crashed") && b.Contains("KEMAS: " + AppInfo.Version) && Support.MailtoUrl("Question","hi",true).StartsWith("mailto:amzarsyaf2002@gmail.com?subject=") && Support.MailtoUrl("Question",new string('x',5000),true).Length < 2100 && Support.GmailUrl("Suggestion","hi",false).Contains("su=KEMAS"), "support report builder"); }
    { var st=Json.Read<Settings>("{\"Theme\":\"light\"}"); Check(st.RemoveLockedAtRestart && !st.WelcomeDone, "new settings defaults"); }
    { var ts=Cleaner.CreateTargets(); Check(ts.Where(Cleaner.IsDeep).All(x=>!x.Default) && ts.Count(Cleaner.IsDeep)==6 && ts.Select(x=>x.Key).Distinct().Count()==ts.Count, "deep targets off by default, unique keys"); }
    { var hf=Json.Read<HistFile>(Json.Write(new HistFile{Items=new List<HistEntry>{new HistEntry{Kind="organize",Title="T",Undo="org:x"}}})); Check(hf.Items.Count==1 && hf.Items[0].Undo=="org:x" && !hf.Items[0].Undone, "history json roundtrip"); }
    // --- settings + export roundtrip
    var s=new Settings(); s.FillDefaults(); s.OrgRules[0].Name="Foto Kahwin"; 
    var back=Json.Read<Settings>(Json.Write(s)); back.FillDefaults();
    Check(back.OrgRules[0].Name=="Foto Kahwin" && back.OrgFolders.Count==5 && back.Theme=="system", "settings json roundtrip (4.1 default theme follows Windows)");
    var prof=Json.Read<OrgProfile>(Json.Write(new OrgProfile{Rules=s.OrgRules,OthersName="Lain",DateFormat=2}));
    Check(prof.Rules.Count==s.OrgRules.Count && prof.OthersName=="Lain" && prof.DateFormat==2, "export/import profile roundtrip");
    var old=Json.Read<Settings>("{\"Theme\":\"light\"}"); old.FillDefaults();
    Check(old.Theme=="light" && old.OrgRules.Count>0 && old.Language=="en" && old.AutoClean=="off", "old/partial settings files get defaults ("+old.Language+","+old.AutoClean+")");
    foreach (var journal in new[] { res.UndoFile, moved.UndoFile })
      if (journal != null && File.Exists(journal+".done")) File.Delete(journal+".done");
    Directory.Delete(root,true);
    Console.WriteLine(fails==0?"ALL PASSED":fails+" FAILED");
    return fails==0 ? 0 : 1;
  }
  static void AppInfoOverride(){}
}
