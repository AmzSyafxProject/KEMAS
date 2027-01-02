// KEMAS 4.0 - extra modules (cleanup, performance, storage, privacy, utilities), built in code on a shared page kit
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Kemas
{
    public class ModRow
    {
        bool selected;
        bool retainedCopy;
        // Retention is scan metadata, independent of the translated Copy label.
        public bool IsRetainedCopy
        {
            get { return retainedCopy; }
            set { retainedCopy = value; if (value) selected = false; }
        }
        public bool CanSelect { get { return !IsRetainedCopy; } }
        public bool Sel
        {
            get { return CanSelect && selected; }
            set { selected = CanSelect && value; }
        }
        public string C0 { get; set; }
        public string C1 { get; set; }
        public string C2 { get; set; }
        public string C3 { get; set; }
        public string C4 { get; set; }
        public object Tag;
        public string DuplicateRetainedPath { get; set; }
        // Snapshot of the two hashed files; never infer identity from their current paths.
        internal FileOps.DuplicateFileIdentity DuplicateFileId, DuplicateRetainedFileId;
        internal string DuplicateDigest;
        internal string CacheSnapshotPath, CacheSnapshotScope;
        internal FileOps.DuplicateFileIdentity CacheSnapshotScopeId;
        internal List<FileOps.CacheItem> CacheSnapshot;
        internal FileOps.CacheItem ShredSnapshot;
        internal string EmptyFolderScopePath, EmptyFolderSnapshotPath;
        internal FileOps.DuplicateFileIdentity EmptyFolderScopeId, EmptyFolderId;
        public long Num;
        public string Glyph { get; set; }
        public Brush Tile { get; set; }
        public Brush PillBg { get; set; }
        public Brush PillFg { get; set; }
    }

    [DataContract] public class HealthDay { [DataMember] public string Day = ""; [DataMember] public int Score; }
    [DataContract] public class HealthFile { [DataMember] public List<HealthDay> Days = new List<HealthDay>(); }

    public static class FileOps
    {
        // Windows 8+ DWORD operation flags; SHFileOperation's ushort cannot express recycle-only.
        const uint RecycleOnlyFlags = 0x00080000u | 0x20000000u | 0x00100000u | 0x2000u | 0x400u | 0x4u;
        const int AbortRecycle = unchecked((int)0x80004004);
        static readonly Guid ShellItemGuid = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        static readonly Guid FileOperationClass = new Guid("3ad05575-8857-4850-9277-11b85bdb8e09");
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern int SHCreateItemFromParsingName(string path, IntPtr bindingContext, ref Guid iid, out IntPtr shellItem);

        // IFileOperation vtable order follows shobjidl_core.h. Unused interface
        // arguments are raw pointers; the recycle adapter uses DeleteItem,
        // while native recovery verification can use MoveItem.
        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IRecycleFileOperation
        {
            [PreserveSig] int Advise(IntPtr sink, out uint cookie);
            [PreserveSig] int Unadvise(uint cookie);
            [PreserveSig] int SetOperationFlags(uint flags);
            [PreserveSig] int SetProgressMessage(IntPtr message);
            [PreserveSig] int SetProgressDialog(IntPtr dialog);
            [PreserveSig] int SetProperties(IntPtr properties);
            [PreserveSig] int SetOwnerWindow(IntPtr hwnd);
            [PreserveSig] int ApplyPropertiesToItem(IntPtr item);
            [PreserveSig] int ApplyPropertiesToItems(IntPtr items);
            [PreserveSig] int RenameItem(IntPtr item, IntPtr name, IntPtr sink);
            [PreserveSig] int RenameItems(IntPtr items, IntPtr name);
            [PreserveSig] int MoveItem(IntPtr item, IntPtr destination, IntPtr name, IntPtr sink);
            [PreserveSig] int MoveItems(IntPtr items, IntPtr destination);
            [PreserveSig] int CopyItem(IntPtr item, IntPtr destination, IntPtr name, IntPtr sink);
            [PreserveSig] int CopyItems(IntPtr items, IntPtr destination);
            [PreserveSig] int DeleteItem(IntPtr item, [MarshalAs(UnmanagedType.Interface)] IRecycleProgressSink sink);
            [PreserveSig] int DeleteItems(IntPtr items);
            [PreserveSig] int NewItem(IntPtr destination, uint attributes, IntPtr name, IntPtr templateName, IntPtr sink);
            [PreserveSig] int PerformOperations();
            [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
        }

        // The COM callback must be visible; raw IShellItem pointers are borrowed
        // for the callback duration. Only opt-in verification retains a
        // reference to the exact newly recycled item for same-STA recovery.
        [ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IRecycleProgressSink
        {
            [PreserveSig] int StartOperations();
            [PreserveSig] int FinishOperations(int result);
            [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr name);
            [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created);
            [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr destination, IntPtr name);
            [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr destination, IntPtr name, int result, IntPtr created);
            [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr destination, IntPtr name);
            [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr destination, IntPtr name, int result, IntPtr created);
            [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
            [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created);
            [PreserveSig] int PreNewItem(uint flags, IntPtr destination, IntPtr name);
            [PreserveSig] int PostNewItem(uint flags, IntPtr destination, IntPtr name, IntPtr templateName, uint attributes, int result, IntPtr created);
            [PreserveSig] int UpdateProgress(uint total, uint done);
            [PreserveSig] int ResetTimer();
            [PreserveSig] int PauseTimer();
            [PreserveSig] int ResumeTimer();
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        public sealed class RecycleProgressSink : IRecycleProgressSink
        {
            internal int Recycled;
            internal bool Failed;
            internal Action<string> Diagnostic;
            internal Func<bool> ValidateBeforeDelete;
            internal bool CaptureCreated;
            internal IntPtr CreatedItem;
            public int StartOperations() { return 0; }
            public int FinishOperations(int result) { Diagnostic?.Invoke("FinishOperations hr=0x" + result.ToString("X8")); if (result < 0) Failed = true; return 0; }
            public int PreRenameItem(uint flags, IntPtr item, IntPtr name) { return AbortRecycle; }
            public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created) { return AbortRecycle; }
            public int PreMoveItem(uint flags, IntPtr item, IntPtr destination, IntPtr name) { return AbortRecycle; }
            public int PostMoveItem(uint flags, IntPtr item, IntPtr destination, IntPtr name, int result, IntPtr created) { return AbortRecycle; }
            public int PreCopyItem(uint flags, IntPtr item, IntPtr destination, IntPtr name) { return AbortRecycle; }
            public int PostCopyItem(uint flags, IntPtr item, IntPtr destination, IntPtr name, int result, IntPtr created) { return AbortRecycle; }
            public int PreDeleteItem(uint flags, IntPtr item)
            {
                Diagnostic?.Invoke("PreDeleteItem flags=0x" + flags.ToString("X8") + ", item=" + (item != IntPtr.Zero));
                // TSF_DELETE_RECYCLE_IF_POSSIBLE is required in addition to FOFX_RECYCLEONDELETE.
                if ((flags & 0x80u) == 0 || item == IntPtr.Zero) { Failed = true; return AbortRecycle; }
                if (ValidateBeforeDelete != null && !ValidateBeforeDelete())
                {
                    Diagnostic?.Invoke("PreDeleteItem rejected changed guarded target");
                    Failed = true;
                    return AbortRecycle;
                }
                return 0;
            }
            public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created)
            {
                Diagnostic?.Invoke("PostDeleteItem flags=0x" + flags.ToString("X8") + ", hr=0x" + result.ToString("X8") + ", created=" + (created != IntPtr.Zero));
                // Microsoft documents created as the newly recycled Shell item,
                // and NULL for a permanent deletion. Never claim the latter as success.
                // RecycleItem can complete with COPYENGINE_S_DONT_PROCESS_CHILDREN
                // (sherrors.h 0x00270008). Do not accept other positive statuses
                // (e.g. user ignored/pending) as evidence of a completed recycle.
                if ((result != 0 && result != 0x00270008) || created == IntPtr.Zero) { Failed = true; return AbortRecycle; }
                if (CaptureCreated)
                {
                    if (CreatedItem != IntPtr.Zero) { Failed = true; return AbortRecycle; }
                    Marshal.AddRef(created);
                    CreatedItem = created;
                }
                Recycled++;
                return 0;
            }
            public int PreNewItem(uint flags, IntPtr destination, IntPtr name) { return AbortRecycle; }
            public int PostNewItem(uint flags, IntPtr destination, IntPtr name, IntPtr templateName, uint attributes, int result, IntPtr created) { return AbortRecycle; }
            public int UpdateProgress(uint total, uint done) { return 0; }
            public int ResetTimer() { return 0; }
            public int PauseTimer() { return 0; }
            public int ResumeTimer() { return 0; }
        }
        /// Moves files or folders to the Recycle Bin (can be restored from there).
        public static bool Recycle(IEnumerable<string> paths)
        {
            return Recycle(paths, null);
        }
        // Opt-in, path-free diagnostics for native shell failure investigation.
        internal static bool Recycle(IEnumerable<string> paths, Action<string> diagnostic)
        {
            return Recycle(paths, diagnostic, null);
        }
        // Test-only receipt: borrowed for callback duration, on the same STA,
        // after the full native recycle operation has succeeded.
        internal static bool Recycle(IEnumerable<string> paths, Action<string> diagnostic, Action<IntPtr> receipt)
        {
            return RecycleGuarded(paths, diagnostic, receipt, null);
        }
        static bool RecycleGuarded(IEnumerable<string> paths, Action<string> diagnostic, Action<IntPtr> receipt, Func<string, bool> validate)
        {
            return RecycleWithNative(paths, (list, flags) => RecycleShell(list, flags, diagnostic, receipt,
                path => !RecoveryRecycleBlocked(path) && (validate == null || validate(path))));
        }
        // The native adapter consumes the exact operation flags and validated request.
        internal static bool RecycleWithNative(IEnumerable<string> paths, Func<List<string>, uint, bool> native)
        {
            if (native == null) return false;
            return RecycleWithShell(paths, list => native(list, RecycleOnlyFlags));
        }
        // Keep request validation testable without invoking destructive native operations.
        internal static bool RecycleWithShell(IEnumerable<string> paths, Func<List<string>, bool> shell)
        {
            if (paths == null || shell == null) return false;
            var list = paths.ToList();
            // A missing or non-drive-absolute source is a skipped request.
            // SHFileOperation ignores undo for non-fully-qualified source names.
            if (list.Count == 0 || list.Any(p => !HasDriveAbsolutePath(p) || (!File.Exists(p) && !Directory.Exists(p)) || RecoveryRecycleBlocked(p))) return false;
            return shell(list);
        }
        static bool HasDriveAbsolutePath(string path)
        {
            // Only ordinary drive-qualified Windows filesystem paths are accepted here.
            // UNC and device namespaces are unsupported for this recycle operation.
            return !string.IsNullOrEmpty(path) && path.Length >= 3 &&
                ((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z')) &&
                path[1] == ':' && path[2] == Path.DirectorySeparatorChar;
        }
        static bool RecycleShell(List<string> list, uint flags, Action<string> diagnostic, Action<IntPtr> receipt, Func<string, bool> validate)
        {
            try
            {
                // The file table runs on a worker; create the COM operation on an STA.
                if (System.Threading.Thread.CurrentThread.GetApartmentState() == System.Threading.ApartmentState.STA)
                    return RecycleOnSta(list, flags, diagnostic, receipt, validate);
                bool result = false;
                var thread = new System.Threading.Thread(() => { try { result = RecycleOnSta(list, flags, diagnostic, receipt, validate); } catch { result = false; } });
                thread.SetApartmentState(System.Threading.ApartmentState.STA);
                thread.Start(); thread.Join();
                return result;
            }
            catch { return false; }
        }

        static bool RecycleOnSta(List<string> list, uint flags, Action<string> diagnostic, Action<IntPtr> receipt, Func<string, bool> validate)
        {
            IRecycleFileOperation operation = null;
            var items = new List<IntPtr>();
            var sinks = new List<RecycleProgressSink>();
            try
            {
                operation = (IRecycleFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(FileOperationClass, true));
                int flagStatus = operation.SetOperationFlags(flags);
                diagnostic?.Invoke("SetOperationFlags hr=0x" + flagStatus.ToString("X8"));
                if (flagStatus != 0) return false;
                foreach (var path in list)
                {
                    if (validate != null && !validate(path))
                    {
                        diagnostic?.Invoke("Native guarded target changed before Shell item resolution");
                        return false;
                    }
                    var iid = ShellItemGuid;
                    IntPtr item;
                    int itemStatus = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item);
                    diagnostic?.Invoke("SHCreateItemFromParsingName hr=0x" + itemStatus.ToString("X8"));
                    if (itemStatus != 0 || item == IntPtr.Zero)
                    {
                        if (item != IntPtr.Zero) Marshal.Release(item);
                        return false;
                    }
                    items.Add(item);
                    var sink = new RecycleProgressSink { Diagnostic = diagnostic, CaptureCreated = receipt != null,
                        ValidateBeforeDelete = validate == null ? (Func<bool>)null : () => validate(path) };
                    sinks.Add(sink);
                    int queued = operation.DeleteItem(item, sink);
                    diagnostic?.Invoke("DeleteItem queue hr=0x" + queued.ToString("X8"));
                    if (queued != 0) return false;
                }
                int performed = operation.PerformOperations();
                bool aborted;
                int abortStatus = operation.GetAnyOperationsAborted(out aborted);
                diagnostic?.Invoke("PerformOperations hr=0x" + performed.ToString("X8") + ", abort query hr=0x" + abortStatus.ToString("X8") + ", aborted=" + aborted);
                foreach (var sink in sinks) diagnostic?.Invoke("Sink result recycled=" + sink.Recycled + ", failed=" + sink.Failed);
                bool success = performed == 0 && abortStatus == 0 && !aborted &&
                    sinks.All(sink => !sink.Failed && sink.Recycled == 1 &&
                        (receipt == null || sink.CreatedItem != IntPtr.Zero));
                if (success && receipt != null)
                    foreach (var sink in sinks) receipt(sink.CreatedItem);
                return success;
            }
            catch (Exception ex) { diagnostic?.Invoke("Recycle adapter exception hr=0x" + ex.HResult.ToString("X8")); return false; } // No fallback to permanent deletion.
            finally
            {
                try { if (operation != null) Marshal.FinalReleaseComObject(operation); }
                finally
                {
                    foreach (var sink in sinks)
                        if (sink.CreatedItem != IntPtr.Zero) Marshal.Release(sink.CreatedItem);
                    foreach (var item in items) Marshal.Release(item);
                    GC.KeepAlive(sinks);
                }
            }
        }
        // Do not open files through redirected ancestors, including the leaf.
        static bool PlainDuplicatePath(string path)
        {
            if (RecoveryPathProtected(path)) return false;
            var attrs = File.GetAttributes(path);
            if ((attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.System)) != 0) return false;
            for (var dir = new FileInfo(path).Directory; dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0 || !dir.Exists) return false;
            return true;
        }
        // FILE_ID_INFO (Win8+): volume identifier plus 128-bit file ID.
        // Compare open handles, not path strings; hard links share this identity.
        [StructLayout(LayoutKind.Sequential)]
        internal struct DuplicateFileIdentity
        {
            public ulong VolumeSerial, FileIdLow, FileIdHigh;
        }
        const int FileIdInfo = 18;
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetFileInformationByHandleEx(Microsoft.Win32.SafeHandles.SafeFileHandle file, int infoClass,
            out DuplicateFileIdentity info, uint bufferSize);
        static bool TryDuplicateIdentity(FileStream stream, out DuplicateFileIdentity identity)
        {
            return GetFileInformationByHandleEx(stream.SafeFileHandle, FileIdInfo, out identity,
                (uint)Marshal.SizeOf(typeof(DuplicateFileIdentity))) &&
                (identity.FileIdLow != 0 || identity.FileIdHigh != 0);
        }
        static bool SameDuplicateIdentity(DuplicateFileIdentity a, DuplicateFileIdentity b)
        {
            return a.VolumeSerial == b.VolumeSerial && a.FileIdLow == b.FileIdLow && a.FileIdHigh == b.FileIdHigh;
        }
        // Duplicate action: compare actual bytes, not only the scan-time size or hash.
#if KEMAS_ENGINE_TESTS
        // Historical Shell regression fixtures only: the path-based handoff
        // cannot bind a move atomically to the verified file identity.
        internal static bool RecycleDuplicateNative(ModRow row, Action<string> diagnostic = null)
        {
            return RecycleDuplicateCore(row, (paths, validate) => RecycleGuarded(paths, diagnostic, null, validate));
        }
        // Substitute only the final boundary for non-destructive engine tests.
        internal static bool RecycleDuplicate(ModRow row, Func<IEnumerable<string>, bool> recycle)
        {
            if (recycle == null) return false;
            return RecycleDuplicateCore(row, (paths, validate) => recycle(paths));
        }
        static bool DuplicatePathStillMatches(string path, DuplicateFileIdentity expected, long size)
        {
            try
            {
                if (!PlainDuplicatePath(path)) return false;
                using (var current = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    DuplicateFileIdentity identity;
                    return TryDuplicateIdentity(current, out identity) && SameDuplicateIdentity(identity, expected) &&
                        current.Length == size && PlainDuplicatePath(path);
                }
            }
            catch { return false; }
        }
        static bool RecycleDuplicateCore(ModRow row, Func<IEnumerable<string>, Func<string, bool>, bool> recycle)
        {
            if (row == null || !row.CanSelect || !row.Sel || recycle == null || row.Num <= 0 || string.IsNullOrEmpty(row.DuplicateDigest)) return false;
            try
            {
                var selectedPath = row.Tag as string;
                var retainedPath = row.DuplicateRetainedPath;
                if (string.IsNullOrWhiteSpace(selectedPath) || string.IsNullOrWhiteSpace(retainedPath) ||
                    !Path.IsPathRooted(selectedPath) || !Path.IsPathRooted(retainedPath)) return false;
                selectedPath = Path.GetFullPath(selectedPath);
                retainedPath = Path.GetFullPath(retainedPath);
                if (StringComparer.OrdinalIgnoreCase.Equals(selectedPath, retainedPath) ||
                    !PlainDuplicatePath(selectedPath) || !PlainDuplicatePath(retainedPath)) return false;
                using (var original = new FileStream(retainedPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var candidate = new FileStream(selectedPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var sha = SHA256.Create())
                {
                    DuplicateFileIdentity originalId, candidateId;
                    if (!TryDuplicateIdentity(original, out originalId) || !TryDuplicateIdentity(candidate, out candidateId) ||
                        SameDuplicateIdentity(originalId, candidateId) ||
                        !SameDuplicateIdentity(originalId, row.DuplicateRetainedFileId) ||
                        !SameDuplicateIdentity(candidateId, row.DuplicateFileId)) return false;
                    if (original.Length != row.Num || candidate.Length != row.Num) return false;
                    var a = new byte[64 * 1024]; var b = new byte[a.Length];
                    int count;
                    while ((count = original.Read(a, 0, a.Length)) > 0)
                    {
                        if (candidate.Read(b, 0, count) != count) return false;
                        for (int i = 0; i < count; i++) if (a[i] != b[i]) return false;
                        sha.TransformBlock(a, 0, count, a, 0);
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    if (!StringComparer.Ordinal.Equals(Convert.ToBase64String(sha.Hash), row.DuplicateDigest)) return false;
                    if (candidate.ReadByte() != -1 || !PlainDuplicatePath(selectedPath) || !PlainDuplicatePath(retainedPath)) return false;
                    // Re-open the path at each Shell handoff, while the originally
                    // verified handles remain open. This rejects substitution before
                    // path resolution and in PreDeleteItem; it does not make the
                    // subsequent Windows path-based move atomic against external changes.
                    long verifiedSize = row.Num;
                    return recycle(new[] { selectedPath }, path =>
                        StringComparer.OrdinalIgnoreCase.Equals(path, selectedPath) &&
                        DuplicatePathStillMatches(retainedPath, originalId, verifiedSize) &&
                        DuplicatePathStillMatches(selectedPath, candidateId, verifiedSize));
                }
            }
            catch { return false; } // Missing, unreadable, locked or ambiguous paths must not reach the shell.
        }
#endif
        // Recovery intent is immutable and survives both successful moves and
        // interrupted/failed attempts. Restoration/reconciliation must validate
        // the recorded identities and digest before this feature is exposed.
        [DataContract]
        internal sealed class DuplicateQuarantineIntent
        {
            [DataMember] public int Version = 1;
            [DataMember] public string Id, OriginalPath, Digest;
            [DataMember] public long Length;
            [DataMember] public ulong VolumeSerial, FileIdLow, FileIdHigh, ParentVolumeSerial, ParentIdLow, ParentIdHigh;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file,
            int infoClass, IntPtr info, uint size);

        // FILE_RENAME_INFO with ReplaceIfExists=false. The tested Windows
        // runner rejected the relative RootDirectory form with ERROR_INVALID_PARAMETER;
        // use the documented absolute-path form with RootDirectory=NULL while
        // the complete destination ancestor chain and vault identity stay pinned.
        // The source remains bound to its verified exclusive handle.
        static bool RenameDuplicateHandle(Microsoft.Win32.SafeHandles.SafeFileHandle source,
            Microsoft.Win32.SafeHandles.SafeFileHandle destination, string fullPath)
        {
            if (!QuarantineOrdinaryPath(fullPath)) return false;
            var name = Encoding.Unicode.GetBytes(fullPath);
            int rootOffset = IntPtr.Size, lengthOffset = rootOffset + IntPtr.Size, nameOffset = lengthOffset + 4;
            int size = checked(nameOffset + name.Length + 2);
            var info = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.Copy(new byte[size], 0, info, size);
                // Zeroed RootDirectory means use the absolute destination path.
                Marshal.WriteInt32(info, lengthOffset, name.Length);
                Marshal.Copy(name, 0, IntPtr.Add(info, nameOffset), name.Length);
                bool renamed = SetFileInformationByHandle(source, 3 /* FileRenameInfo */, info, (uint)size);
#if KEMAS_ENGINE_TESTS
                int renameError = renamed ? 0 : Marshal.GetLastWin32Error();
                Console.WriteLine("INFO quarantine native rename result=" + renamed + ", win32=" + renameError);
#endif
                return renamed;
            }
            finally { Marshal.FreeHGlobal(info); GC.KeepAlive(destination); }
        }
        static bool QuarantineOrdinaryPath(string path)
        {
            return HasDriveAbsolutePath(path) && path.IndexOf(':', 2) < 0;
        }
        internal const string RecoveryVaultName = ".KEMAS-Recovery";
        const string RecoveryVaultMarker = ".kemas-vault-v1";
        // Protect the reserved component independently of marker state, even
        // in synthetic/custom scan roots. A missing marker is never permission.
        internal static bool RecoveryNameInPath(string path)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf(RecoveryVaultName, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(part => StringComparer.OrdinalIgnoreCase.Equals(part.TrimEnd('.', ' '), RecoveryVaultName));
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        static extern uint GetFinalPathNameByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle handle,
            StringBuilder path, uint length, uint flags);
        static bool TryFinalRecoveryPath(Microsoft.Win32.SafeHandles.SafeFileHandle handle, out string path)
        {
            path = null;
            if (handle.IsInvalid) return false;
            var buffer = new StringBuilder(1024);
            uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
            if (length == 0 || length >= 32768) return false;
            if (length >= buffer.Capacity)
            {
                buffer = new StringBuilder((int)length + 1);
                length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
                if (length == 0 || length >= buffer.Capacity) return false;
            }
            path = buffer.ToString();
            return !string.IsNullOrEmpty(path);
        }
        static bool RecoveryHandleProtected(Microsoft.Win32.SafeHandles.SafeFileHandle handle)
        {
            string final;
            return !TryFinalRecoveryPath(handle, out final) || RecoveryNameInPath(final);
        }
        // Existing path or nearest existing parent. Unknown/unsupported path
        // resolution fails closed; DOS aliases and junctions into the vault
        // cannot authorize an ordinary action.
        internal static bool RecoveryPathProtected(string path)
        {
            try
            {
                if (!QuarantineOrdinaryPath(path)) return true;
                var full = Path.GetFullPath(path);
                if (RecoveryNameInPath(full)) return true;
                for (var current = full; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
                {
                    try { File.GetAttributes(current); }
                    catch (FileNotFoundException) { continue; }
                    catch (DirectoryNotFoundException) { continue; }
                    using (var handle = CreateFileW(current, 0x80u, 7u, IntPtr.Zero, 3u, 0x02000000u, IntPtr.Zero))
                        return RecoveryHandleProtected(handle);
                }
            }
            catch { }
            return true;
        }
        static bool RecoveryRecycleBlocked(string path)
        {
            if (RecoveryPathProtected(path)) return true;
            try
            {
                if (!Directory.Exists(path)) return false;
                // A containing profile is never a recyclable folder. Also
                // refuse a supplied directory with a reserved immediate child.
                var child = Path.Combine(path, RecoveryVaultName);
                if (Directory.Exists(child) || File.Exists(child)) return true;
                var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!QuarantineOrdinaryPath(profile)) return true;
                // Compare resolved directory paths to include ordinary aliases.
                using (var target = CreateFileW(path, 0x80u, 7u, IntPtr.Zero, 3u, 0x02000000u, IntPtr.Zero))
                {
                    string targetPath;
                    if (!TryFinalRecoveryPath(target, out targetPath)) return true;
                    targetPath = targetPath.TrimEnd(Path.DirectorySeparatorChar);
                    // A vault is only allowed in a plain ordinary profile;
                    // compare to the known local profile path without opening it.
                    var homePath = @"\\?\" + Path.GetFullPath(profile).TrimEnd(Path.DirectorySeparatorChar);
                    return StringComparer.OrdinalIgnoreCase.Equals(targetPath, homePath) ||
                        homePath.StartsWith(targetPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return true; }
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CreateDirectoryW(string path, IntPtr securityAttributes);

        static byte[] RecoveryMarkerBytes(DuplicateFileIdentity scope, DuplicateFileIdentity vault)
        {
            // The marker identifies these exact directories, not just a folder
            // name. Copying a marker cannot authorize a different folder.
            return Encoding.ASCII.GetBytes("KEMAS-RECOVERY-V1|" +
                scope.VolumeSerial.ToString("X16") + "|" + scope.FileIdLow.ToString("X16") + "|" +
                scope.FileIdHigh.ToString("X16") + "|" + vault.VolumeSerial.ToString("X16") + "|" +
                vault.FileIdLow.ToString("X16") + "|" + vault.FileIdHigh.ToString("X16"));
        }
        // Call only with an explicit trusted user profile (fixture root in
        // tests). Read-only callers cannot create the vault. A pre-existing
        // unmarked folder is never adopted, even if empty.
        internal static bool WithUserRecoveryVault(string profileRoot, bool create, Func<string, bool> work)
        {
            if (!QuarantineOrdinaryPath(profileRoot) || work == null) return false;
            try
            {
                var profile = NormalizeEmptyPath(profileRoot);
                if (profile == null || !QuarantineOrdinaryPath(profile) || Path.GetDirectoryName(profile) == null) return false;
                var vault = Path.Combine(profile, RecoveryVaultName);
                return WithPlainDirectory(profile, null, profileId =>
                {
                    if ((File.GetAttributes(profile) & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) return false;
                    bool created = false;
                    if (create)
                    {
                        created = CreateDirectoryW(vault, IntPtr.Zero);
                        if (!created && Marshal.GetLastWin32Error() != 183) return false;
                    }
                    return WithPlainDirectory(vault, null, vaultId =>
                    {
                        if (profileId.VolumeSerial != vaultId.VolumeSerial ||
                            (File.GetAttributes(vault) & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) return false;
                        var marker = Path.Combine(vault, RecoveryVaultMarker);
                        var expected = RecoveryMarkerBytes(profileId, vaultId);
                        DuplicateFileIdentity? written = null;
                        if (created)
                        {
                            // Refuse unexpected existing entries. The marker
                            // is create-new and flushed, never overwritten.
                            if (Directory.EnumerateFileSystemEntries(vault).Any()) return false;
                            using (var stream = new FileStream(marker, FileMode.CreateNew, FileAccess.ReadWrite,
                                FileShare.Read, 4096, FileOptions.WriteThrough))
                            {
                                stream.Write(expected, 0, expected.Length);
                                stream.Flush(true);
                                DuplicateFileIdentity id;
                                if (!TryDuplicateIdentity(stream, out id)) return false;
                                written = id;
                            }
                        }
                        using (var handle = CreateFileW(marker, 0x80000080u, 1u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero))
                        {
                            CacheItem item; CacheHandleInfo info;
                            if (!ReadCacheHandle(handle, marker, out item, out info) || item.Directory || info.Links != 1 ||
                                item.Bytes != expected.Length || (written.HasValue && !SameDuplicateIdentity(written.Value, item.Id))) return false;
                            using (var stream = new FileStream(handle, FileAccess.Read, 4096, false))
                            {
                                for (int i = 0; i < expected.Length; i++) if (stream.ReadByte() != expected[i]) return false;
                                return stream.ReadByte() == -1 && work(vault);
                            }
                        }
                    });
                });
            }
            catch { return false; }
        }
        static bool QuarantineCompare(FileStream original, FileStream candidate, ModRow row)
        {
            if (original.Length != row.Num || candidate.Length != row.Num) return false;
            using (var sha = SHA256.Create())
            {
                var a = new byte[64 * 1024]; var b = new byte[a.Length];
                int count;
                while ((count = original.Read(a, 0, a.Length)) > 0)
                {
                    int offset = 0;
                    while (offset < count)
                    {
                        int read = candidate.Read(b, offset, count - offset);
                        if (read == 0) return false;
                        offset += read;
                    }
                    for (int i = 0; i < count; i++) if (a[i] != b[i]) return false;
                    sha.TransformBlock(a, 0, count, a, 0);
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                return candidate.ReadByte() == -1 &&
                    StringComparer.Ordinal.Equals(Convert.ToBase64String(sha.Hash), row.DuplicateDigest);
            }
        }
        // Create-new only, flush before any mutation, then reopen with no
        // reparse traversal and no write/delete sharing. A swapped or changed
        // journal cannot authorize a move. Don't remove an ambiguous journal;
        // reconciliation is a separate recovery operation.
        static bool WithQuarantineIntent(string journalPath, DuplicateQuarantineIntent intent, Func<bool> move)
        {
            var bytes = Encoding.UTF8.GetBytes(Json.Write(intent));
            if (bytes.Length == 0) return false;
            DuplicateFileIdentity writtenId;
            using (var journal = new FileStream(journalPath, FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.Read, 4096, FileOptions.WriteThrough))
            {
                journal.Write(bytes, 0, bytes.Length);
                journal.Flush(true);
                if (!TryDuplicateIdentity(journal, out writtenId)) return false;
            }
            using (var handle = CreateFileW(journalPath, 0x80000080u, 1u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero))
            {
                CacheItem item; CacheHandleInfo info;
                if (!ReadCacheHandle(handle, journalPath, out item, out info) || item.Directory ||
                    info.Links != 1 || !SameDuplicateIdentity(item.Id, writtenId) || item.Bytes != bytes.Length) return false;
                using (var journal = new FileStream(handle, FileAccess.Read, 4096, false))
                {
                    for (int i = 0; i < bytes.Length; i++) if (journal.ReadByte() != bytes[i]) return false;
                    return journal.ReadByte() == -1 && move();
                }
            }
        }
        // Not wired to user actions yet. The explicit vault and record ID also
        // support synthetic end-to-end Windows tests. Caller must supply the
        // dedicated, prepared vault (same volume, plain directory).
        internal static bool TryQuarantineDuplicate(ModRow row, string vault, Guid recordId, Action afterIntent = null)
        {
            if (row == null || !row.CanSelect || !row.Sel || row.Num <= 0 ||
                string.IsNullOrEmpty(row.DuplicateDigest) || recordId == Guid.Empty) return false;
            try
            {
                var selected = row.Tag as string;
                var retained = row.DuplicateRetainedPath;
                if (!QuarantineOrdinaryPath(selected) || !QuarantineOrdinaryPath(retained) ||
                    !QuarantineOrdinaryPath(vault)) return false;
                selected = Path.GetFullPath(selected); retained = Path.GetFullPath(retained);
                vault = NormalizeEmptyPath(vault);
                if (vault == null || Path.GetDirectoryName(vault) == null ||
                    !QuarantineOrdinaryPath(selected) || !QuarantineOrdinaryPath(retained) ||
                    !QuarantineOrdinaryPath(vault) || RecoveryNameInPath(selected) || RecoveryNameInPath(retained) ||
                    StringComparer.OrdinalIgnoreCase.Equals(selected, retained) ||
                    selected.StartsWith(vault + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    retained.StartsWith(vault + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
                var selectedParent = Path.GetDirectoryName(selected);
                var retainedParent = Path.GetDirectoryName(retained);
                var id = recordId.ToString("N");
                return WithPlainDirectory(selectedParent, null, parentId =>
                    WithPlainDirectory(retainedParent, null, retainedParentId =>
                    WithPlainDirectory(vault, null, vaultId =>
                    {
                        if (vaultId.VolumeSerial != row.DuplicateFileId.VolumeSerial ||
                            parentId.VolumeSerial != row.DuplicateFileId.VolumeSerial) return false;
                        // Deny writes and renames to the retained copy; deny all
                        // external opens requesting read/write/delete to the
                        // candidate while its own handle carries DELETE access.
                        using (var originalHandle = CreateFileW(retained, 0x80000080u, 1u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero))
                        using (var candidateHandle = CreateFileW(selected, 0x80010080u, 0u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero))
                        using (var vaultHandle = CreateFileW(vault, 0xA0u, 3u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero))
                        {
                            CacheItem originalItem, candidateItem;
                            CacheHandleInfo originalInfo, candidateInfo, vaultInfo;
                            DuplicateFileIdentity currentVault;
                            if (!ReadCacheHandle(originalHandle, retained, out originalItem, out originalInfo) || originalItem.Directory ||
                                !ReadCacheHandle(candidateHandle, selected, out candidateItem, out candidateInfo) || candidateItem.Directory ||
                                candidateInfo.Links != 1 || RecoveryHandleProtected(originalHandle) || RecoveryHandleProtected(candidateHandle) ||
                                (candidateInfo.Attributes & (uint)FileAttributes.ReadOnly) != 0 ||
                                SameDuplicateIdentity(originalItem.Id, candidateItem.Id) ||
                                !SameDuplicateIdentity(originalItem.Id, row.DuplicateRetainedFileId) ||
                                !SameDuplicateIdentity(candidateItem.Id, row.DuplicateFileId) ||
                                vaultHandle.IsInvalid || !GetFileInformationByHandle(vaultHandle, out vaultInfo) ||
                                (vaultInfo.Attributes & (uint)FileAttributes.Directory) == 0 ||
                                (vaultInfo.Attributes & (uint)(FileAttributes.ReparsePoint | FileAttributes.System)) != 0 ||
                                !GetFileInformationByHandleEx(vaultHandle, FileIdInfo, out currentVault,
                                    (uint)Marshal.SizeOf(typeof(DuplicateFileIdentity))) ||
                                !SameDuplicateIdentity(currentVault, vaultId)) return false;
                            using (var original = new FileStream(originalHandle, FileAccess.Read, 64 * 1024, false))
                            using (var candidate = new FileStream(candidateHandle, FileAccess.Read, 64 * 1024, false))
                            {
                                if (!QuarantineCompare(original, candidate, row)) return false;
                                var intent = new DuplicateQuarantineIntent
                                {
                                    Id = id, OriginalPath = selected, Digest = row.DuplicateDigest, Length = row.Num,
                                    VolumeSerial = candidateItem.Id.VolumeSerial, FileIdLow = candidateItem.Id.FileIdLow,
                                    FileIdHigh = candidateItem.Id.FileIdHigh, ParentVolumeSerial = parentId.VolumeSerial,
                                    ParentIdLow = parentId.FileIdLow, ParentIdHigh = parentId.FileIdHigh
                                };
                                return WithQuarantineIntent(Path.Combine(vault, id + ".json"), intent, () =>
                                {
                                    // Optional fixture scheduling boundary; no
                                    // production caller supplies this callback.
                                    if (afterIntent != null) afterIntent();
                                    return RenameDuplicateHandle(candidateHandle, vaultHandle, Path.Combine(vault, id + ".bin"));
                                });
                            }
                        }
                    })));
            }
            catch { return false; } // No fallback deletion or copy-and-delete.
        }
        // Read one bounded immutable recovery record while the caller pins
        // its vault directory. The journal remains locked through restoration.
        static bool WithStoredQuarantineIntent(string vault, Guid recordId, Func<DuplicateQuarantineIntent, bool> work)
        {
            var id = recordId.ToString("N");
            var journalPath = Path.Combine(vault, id + ".json");
            using (var handle = CreateFileW(journalPath, 0x80000080u, 1u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero))
            {
                CacheItem item; CacheHandleInfo info;
                if (!ReadCacheHandle(handle, journalPath, out item, out info) || item.Directory ||
                    info.Links != 1 || item.Bytes <= 0 || item.Bytes > 64 * 1024) return false;
                using (var journal = new FileStream(handle, FileAccess.Read, 4096, false))
                {
                    var bytes = new byte[(int)item.Bytes];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int read = journal.Read(bytes, offset, bytes.Length - offset);
                        if (read == 0) return false;
                        offset += read;
                    }
                    if (journal.ReadByte() != -1) return false;
                    var intent = Json.Read<DuplicateQuarantineIntent>(new UTF8Encoding(false, true).GetString(bytes));
                    if (intent == null || intent.Version != 1 || !StringComparer.Ordinal.Equals(id, intent.Id) ||
                        !QuarantineOrdinaryPath(intent.OriginalPath) || intent.Length <= 0 ||
                        string.IsNullOrEmpty(intent.Digest) || Convert.FromBase64String(intent.Digest).Length != 32 ||
                        (intent.FileIdLow == 0 && intent.FileIdHigh == 0) ||
                        (intent.ParentIdLow == 0 && intent.ParentIdHigh == 0) ||
                        intent.ParentVolumeSerial != intent.VolumeSerial) return false;
                    return work(intent);
                }
            }
        }
        static DuplicateFileIdentity QuarantinePayloadIdentity(DuplicateQuarantineIntent intent)
        {
            return new DuplicateFileIdentity { VolumeSerial = intent.VolumeSerial, FileIdLow = intent.FileIdLow, FileIdHigh = intent.FileIdHigh };
        }
        static DuplicateFileIdentity QuarantineParentIdentity(DuplicateQuarantineIntent intent)
        {
            return new DuplicateFileIdentity { VolumeSerial = intent.ParentVolumeSerial, FileIdLow = intent.ParentIdLow, FileIdHigh = intent.ParentIdHigh };
        }
        // Journal-only restore: no trusted in-memory scan row is required.
        // No parent creation, overwrite, fallback deletion or journal consumption.
        // This remains unexposed until vault reconciliation and UI are verified.
        internal static bool TryRestoreQuarantinedDuplicate(string vault, Guid recordId, string originalScope, Action beforeRename = null)
        {
            if (recordId == Guid.Empty || !QuarantineOrdinaryPath(vault) || !QuarantineOrdinaryPath(originalScope)) return false;
            try
            {
                vault = NormalizeEmptyPath(vault);
                originalScope = NormalizeEmptyPath(originalScope);
                if (vault == null || originalScope == null || !QuarantineOrdinaryPath(vault) ||
                    !QuarantineOrdinaryPath(originalScope)) return false;
                return WithPlainDirectory(originalScope, null, scopeId =>
                    WithPlainDirectory(vault, null, vaultId =>
                    WithStoredQuarantineIntent(vault, recordId, intent =>
                    {
                        var originalPath = Path.GetFullPath(intent.OriginalPath);
                        if (!QuarantineOrdinaryPath(originalPath) ||
                            !StringComparer.OrdinalIgnoreCase.Equals(originalPath, intent.OriginalPath) ||
                            !originalPath.StartsWith(originalScope + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                            originalPath.StartsWith(vault + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                            vaultId.VolumeSerial != intent.VolumeSerial) return false;
                        var parent = Path.GetDirectoryName(originalPath);
                        var payload = Path.Combine(vault, recordId.ToString("N") + ".bin");
                        return WithPlainDirectory(parent, QuarantineParentIdentity(intent), parentId =>
                        {
                            using (var source = CreateFileW(payload, 0x80010080u, 0u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero))
                            using (var destination = CreateFileW(parent, 0xA0u, 3u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero))
                            {
                                CacheItem item; CacheHandleInfo itemInfo, parentInfo;
                                DuplicateFileIdentity currentParent;
                                if (!ReadCacheHandle(source, payload, out item, out itemInfo) || item.Directory ||
                                    itemInfo.Links != 1 || (itemInfo.Attributes & (uint)FileAttributes.ReadOnly) != 0 ||
                                    item.Bytes != intent.Length || !SameDuplicateIdentity(item.Id, QuarantinePayloadIdentity(intent)) ||
                                    destination.IsInvalid || !GetFileInformationByHandle(destination, out parentInfo) ||
                                    (parentInfo.Attributes & (uint)FileAttributes.Directory) == 0 ||
                                    (parentInfo.Attributes & (uint)(FileAttributes.ReparsePoint | FileAttributes.System)) != 0 ||
                                    !GetFileInformationByHandleEx(destination, FileIdInfo, out currentParent,
                                        (uint)Marshal.SizeOf(typeof(DuplicateFileIdentity))) ||
                                    !SameDuplicateIdentity(currentParent, parentId)) return false;
                                using (var stream = new FileStream(source, FileAccess.Read, 64 * 1024, false))
                                using (var sha = SHA256.Create())
                                {
                                    if (!StringComparer.Ordinal.Equals(Convert.ToBase64String(sha.ComputeHash(stream)), intent.Digest)) return false;
                                    if (beforeRename != null) beforeRename(); // synthetic scheduling boundary
                                    return RenameDuplicateHandle(source, destination, originalPath);
                                }
                            }
                        });
                    })));
            }
            catch { return false; }
        }
        internal enum QuarantineState
        {
            Recoverable, OriginalOccupied, AtOriginal, OriginalParentUnavailable,
            PayloadConflict, InvalidJournal, MissingOrUnknown, OrphanPayload
        }
        internal sealed class QuarantineRecord
        {
            public Guid Id { get; set; }
            public QuarantineState State { get; set; }
            public string OriginalPath { get; set; }
            public long Length { get; set; }
        }
        internal sealed class QuarantineInspection
        {
            public bool Complete { get; set; }
            public int UnrecognizedEntries { get; set; }
            public List<QuarantineRecord> Records { get; set; } = new List<QuarantineRecord>();
        }
        enum QuarantineProbe { Missing, Match, Other }
        // A status is an observation, never permission to act. Restore
        // independently rechecks all data; access or identity uncertainty is
        // never treated as absence. No writes occur in this scan.
        static QuarantineProbe ProbeQuarantineFile(string path, DuplicateQuarantineIntent intent,
            bool payload, Func<bool> cancelled)
        {
            try
            {
                if (cancelled()) return QuarantineProbe.Other;
                var attrs = File.GetAttributes(path);
                if ((attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
                    return QuarantineProbe.Other;
                using (var handle = CreateFileW(path, 0x80000080u, 1u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero))
                {
                    CacheItem item; CacheHandleInfo info;
                    if (!ReadCacheHandle(handle, path, out item, out info) || item.Directory ||
                        item.Bytes != intent.Length || !SameDuplicateIdentity(item.Id, QuarantinePayloadIdentity(intent)) ||
                        (payload && (info.Links != 1 || (info.Attributes & (uint)FileAttributes.ReadOnly) != 0))) return QuarantineProbe.Other;
                    using (var stream = new FileStream(handle, FileAccess.Read, 64 * 1024, false))
                    using (var sha = SHA256.Create())
                    {
                        var bytes = new byte[64 * 1024]; long length = 0;
                        while (!cancelled())
                        {
                            int count = stream.Read(bytes, 0, bytes.Length);
                            if (count == 0)
                            {
                                sha.TransformFinalBlock(new byte[0], 0, 0);
                                return length == intent.Length && !cancelled() &&
                                    StringComparer.Ordinal.Equals(Convert.ToBase64String(sha.Hash), intent.Digest)
                                    ? QuarantineProbe.Match : QuarantineProbe.Other;
                            }
                            length += count;
                            if (length > intent.Length) return QuarantineProbe.Other;
                            sha.TransformBlock(bytes, 0, count, bytes, 0);
                        }
                        return QuarantineProbe.Other;
                    }
                }
            }
            catch (FileNotFoundException) { return QuarantineProbe.Missing; }
            catch (DirectoryNotFoundException) { return QuarantineProbe.Missing; }
            catch { return QuarantineProbe.Other; }
        }
        static QuarantineRecord InspectQuarantineRecord(string vault, string scope, Guid id,
            DuplicateFileIdentity vaultId, Func<bool> cancelled)
        {
            var record = new QuarantineRecord { Id = id, State = QuarantineState.InvalidJournal };
            try
            {
                bool valid = WithStoredQuarantineIntent(vault, id, intent =>
                {
                    var original = Path.GetFullPath(intent.OriginalPath);
                    if (!QuarantineOrdinaryPath(original) ||
                        !StringComparer.OrdinalIgnoreCase.Equals(original, intent.OriginalPath) ||
                        !original.StartsWith(scope + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                        original.StartsWith(vault + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                        vaultId.VolumeSerial != intent.VolumeSerial) return false;
                    record.OriginalPath = original; record.Length = intent.Length;
                    var payload = ProbeQuarantineFile(Path.Combine(vault, id.ToString("N") + ".bin"), intent, true, cancelled);
                    if (payload == QuarantineProbe.Other)
                    {
                        record.State = QuarantineState.PayloadConflict;
                        return true;
                    }
                    QuarantineProbe originalProbe = QuarantineProbe.Other;
                    bool parentVerified = WithPlainDirectory(Path.GetDirectoryName(original), QuarantineParentIdentity(intent), parentId =>
                    {
                        originalProbe = ProbeQuarantineFile(original, intent, false, cancelled);
                        return true;
                    });
                    if (!parentVerified)
                        record.State = payload == QuarantineProbe.Match ? QuarantineState.OriginalParentUnavailable : QuarantineState.MissingOrUnknown;
                    else if (payload == QuarantineProbe.Match)
                        record.State = originalProbe == QuarantineProbe.Missing ? QuarantineState.Recoverable : QuarantineState.OriginalOccupied;
                    else
                        record.State = originalProbe == QuarantineProbe.Match ? QuarantineState.AtOriginal : QuarantineState.MissingOrUnknown;
                    return true;
                });
                if (!valid)
                {
                    record.State = QuarantineState.InvalidJournal;
                    record.OriginalPath = null; record.Length = 0;
                }
            }
            catch
            {
                record.State = QuarantineState.InvalidJournal;
                record.OriginalPath = null; record.Length = 0;
            }
            return record;
        }
        // Bounded top-level inventory of journal/payload IDs. An incomplete
        // or cancelled scan returns no actionable records, not a false empty
        // successful result. Unrecognized entries are counted, never removed.
        internal static QuarantineInspection InspectQuarantine(string vault, string originalScope, Func<bool> cancelled, int maxEntries)
        {
            return InspectQuarantineCore(vault, originalScope, cancelled, maxEntries, false);
        }
        // Read-only user-facing boundary. The known marker is ignored only
        // while the identity-bound vault and marker are validated and pinned.
        internal static QuarantineInspection InspectUserQuarantine(string profileRoot, Func<bool> cancelled, int maxEntries)
        {
            var result = new QuarantineInspection();
            cancelled = cancelled ?? (() => false);
            try
            {
                if (maxEntries <= 0 || cancelled() || !QuarantineOrdinaryPath(profileRoot)) return result;
                var profile = NormalizeEmptyPath(profileRoot);
                if (profile == null || RecoveryNameInPath(profile)) return result;
                if (WithUserRecoveryVault(profile, false, vault =>
                {
                    result = InspectQuarantineCore(vault, profile, cancelled, maxEntries, true);
                    return true;
                })) return result;
                // A missing vault is an empty inventory, not an error. Only
                // report absence after pinning the existing profile and an
                // actual not-found result; access/marker failures stay unknown.
                bool absent = WithPlainDirectory(profile, null, profileId =>
                {
                    if ((File.GetAttributes(profile) & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0 ||
                        cancelled()) return false;
                    try { File.GetAttributes(Path.Combine(profile, RecoveryVaultName)); return false; }
                    catch (FileNotFoundException) { return true; }
                    catch (DirectoryNotFoundException) { return true; }
                });
                if (absent && !cancelled()) result.Complete = true;
            }
            catch { } // Unavailable or incomplete: never expose actionable rows.
            return result;
        }
        // The scanned candidate and retained file must both belong to the
        // same explicit ordinary profile, never an app-data/reserved scope.
        static bool DuplicateProfilePathAllowed(string profile, string path)
        {
            if (!QuarantineOrdinaryPath(path) || RecoveryNameInPath(path)) return false;
            var full = Path.GetFullPath(path);
            if (!full.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
            var first = full.Substring(profile.Length + 1).Split(Path.DirectorySeparatorChar)[0];
            return first.Length > 0 && !StringComparer.OrdinalIgnoreCase.Equals(first, "AppData") &&
                !first.StartsWith(".", StringComparison.Ordinal) && !RecoveryPathProtected(full);
        }
        internal static bool TryMoveUserDuplicate(string profileRoot, ModRow row, Guid recordId)
        {
            if (row == null || !row.CanSelect || !row.Sel || row.Num <= 0 ||
                string.IsNullOrEmpty(row.DuplicateDigest) || recordId == Guid.Empty) return false;
            try
            {
                if (!QuarantineOrdinaryPath(profileRoot)) return false;
                var profile = NormalizeEmptyPath(profileRoot);
                if (profile == null || RecoveryNameInPath(profile) || RecoveryPathProtected(profile) ||
                    !DuplicateProfilePathAllowed(profile, row.Tag as string) ||
                    !DuplicateProfilePathAllowed(profile, row.DuplicateRetainedPath)) return false;
                // An explicit valid request alone may create the marked vault.
                // The primitive independently pins both parent chains and
                // verifies file identities, exact content and same volume.
                return WithUserRecoveryVault(profile, true, vault => TryQuarantineDuplicate(row, vault, recordId));
            }
            catch { return false; }
        }
        internal static bool TryRestoreUserQuarantine(string profileRoot, Guid recordId)
        {
            try
            {
                if (recordId == Guid.Empty || !QuarantineOrdinaryPath(profileRoot)) return false;
                var profile = NormalizeEmptyPath(profileRoot);
                return profile != null && !RecoveryNameInPath(profile) &&
                    WithUserRecoveryVault(profile, false, vault => TryRestoreQuarantinedDuplicate(vault, recordId, profile));
            }
            catch { return false; }
        }
        static QuarantineInspection InspectQuarantineCore(string vault, string originalScope, Func<bool> cancelled, int maxEntries, bool validatedMarker)
        {
            var result = new QuarantineInspection();
            cancelled = cancelled ?? (() => false);
            try
            {
                if (!QuarantineOrdinaryPath(vault) || !QuarantineOrdinaryPath(originalScope) ||
                    maxEntries <= 0 || cancelled()) return result;
                vault = NormalizeEmptyPath(vault); originalScope = NormalizeEmptyPath(originalScope);
                if (vault == null || originalScope == null || !QuarantineOrdinaryPath(vault) ||
                    !QuarantineOrdinaryPath(originalScope)) return result;
                var records = new List<QuarantineRecord>();
                int unrecognized = 0;
                bool complete = WithPlainDirectory(originalScope, null, scopeId =>
                    WithPlainDirectory(vault, null, vaultId =>
                    {
                        var journals = new HashSet<Guid>(); var payloads = new HashSet<Guid>();
                        int examined = 0;
                        foreach (var entry in Directory.EnumerateFileSystemEntries(vault))
                        {
                            if (cancelled() || ++examined > maxEntries) return false;
                            var name = Path.GetFileName(entry);
                            if (validatedMarker && StringComparer.Ordinal.Equals(name, RecoveryVaultMarker)) continue;
                            var ext = Path.GetExtension(name);
                            Guid id;
                            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out id) || id == Guid.Empty)
                            {
                                unrecognized++;
                                continue;
                            }
                            if (StringComparer.OrdinalIgnoreCase.Equals(ext, ".json"))
                            { if (!journals.Add(id)) return false; }
                            else if (StringComparer.OrdinalIgnoreCase.Equals(ext, ".bin"))
                            { if (!payloads.Add(id)) return false; }
                            else unrecognized++;
                        }
                        foreach (var id in journals.Union(payloads).OrderBy(x => x))
                        {
                            if (cancelled()) return false;
                            records.Add(journals.Contains(id)
                                ? InspectQuarantineRecord(vault, originalScope, id, vaultId, cancelled)
                                : new QuarantineRecord { Id = id, State = QuarantineState.OrphanPayload });
                        }
                        return !cancelled();
                    }));
                if (complete && !cancelled())
                {
                    result.Records = records;
                    result.UnrecognizedEntries = unrecognized;
                    result.Complete = true;
                }
            }
            catch { } // Keep incomplete result with no records.
            return result;
        }
        // Only an explicitly selected, unchanged, ordinary file can be
        // shredded. The validated exclusive handle is used for both overwrite
        // and disposition; never reset attributes or reopen/rename by path.
        internal static bool ShredFile(string path, CacheItem expected)
        {
            try
            {
                if (expected == null || expected.Directory || !QuarantineOrdinaryPath(path)) return false;
                path = Path.GetFullPath(path);
                if (RecoveryNameInPath(path) || !StringComparer.OrdinalIgnoreCase.Equals(path, expected.Path)) return false;
                return WithPlainDirectory(Path.GetDirectoryName(path), null, parentId =>
                {
                    using (var handle = CreateFileW(path, 0x40010080u, 0u, IntPtr.Zero, 3u, 0x00200000u, IntPtr.Zero))
                    {
                        CacheItem actual; CacheHandleInfo info;
                        if (RecoveryHandleProtected(handle) || !ReadCacheHandle(handle, path, out actual, out info) ||
                            actual.Directory || info.Links != 1 || (info.Attributes & (uint)FileAttributes.ReadOnly) != 0 ||
                            !SameDuplicateIdentity(actual.Id, expected.Id) || actual.Bytes != expected.Bytes ||
                            actual.Written != expected.Written) return false;
                        using (var rnd = RandomNumberGenerator.Create())
                        using (var fs = new FileStream(handle, FileAccess.Write, 64 * 1024, false))
                        {
                            var buf = new byte[64 * 1024]; long left = actual.Bytes;
                            while (left > 0)
                            {
                                rnd.GetBytes(buf); int n = (int)Math.Min(buf.Length, left);
                                fs.Write(buf, 0, n); left -= n;
                            }
                            fs.Flush(true);
                            byte delete = 1;
                            return SetFileInformationByHandle(handle, 4 /* FileDispositionInfo */, ref delete, 1u);
                        }
                    }
                });
            }
            catch { return false; }
        }
        // Scan seam: explicit input allows isolated fixtures without walking personal files.
        public static List<ModRow> FindDuplicateRows(IEnumerable<FileInfo> files, Func<bool> cancel, Func<string, string, string> translate)
        {
            var bySize = new Dictionary<long, List<FileInfo>>();
            foreach (var f in files) { long len; try { len = f.Length; } catch { continue; } if (len < 1024 * 1024) continue; List<FileInfo> l; if (!bySize.TryGetValue(len, out l)) bySize[len] = l = new List<FileInfo>(); l.Add(f); }
            var rows = new List<ModRow>(); int grp = 0;
            using (var sha = SHA256.Create())
                foreach (var kv in bySize.Where(k => k.Value.Count > 1).OrderByDescending(k => k.Key))
                {
                    if (cancel()) break;
                    var byHash = new Dictionary<string, List<FileInfo>>();
                    var identities = new Dictionary<FileInfo, DuplicateFileIdentity>();
                    foreach (var f in kv.Value)
                    {
                        try
                        {
                            if (!PlainDuplicatePath(f.FullName)) continue;
                            string h; DuplicateFileIdentity identity;
                            using (var s = f.OpenRead())
                            {
                                if (s.Length != kv.Key || !TryDuplicateIdentity(s, out identity)) continue;
                                h = Convert.ToBase64String(sha.ComputeHash(s));
                            }
                            identities[f] = identity;
                            List<FileInfo> l;
                            if (!byHash.TryGetValue(h, out l)) byHash[h] = l = new List<FileInfo>();
                            l.Add(f);
                        }
                        catch { } // No snapshot means no actionable duplicate row.
                    }
                    foreach (var g in byHash.Where(v => v.Value.Count > 1))
                    {
                        grp++; int i = 0;
                        var ordered = g.Value.OrderBy(x => x.LastWriteTime).ThenBy(x => x.FullName, StringComparer.OrdinalIgnoreCase).ToList();
                        var retainedPath = ordered[0].FullName;
                        foreach (var f in ordered)
                        {
                            bool retained = i++ == 0;
                            rows.Add(new ModRow { C0 = f.Name, C1 = f.DirectoryName, C2 = Fmt.Size(kv.Key), C3 = "#" + grp, C4 = retained ? translate("Original (oldest)", "Asal (tertua)") : translate("Duplicate", "Pendua"), IsRetainedCopy = retained, DuplicateRetainedPath = retainedPath, DuplicateFileId = identities[f], DuplicateRetainedFileId = identities[ordered[0]], DuplicateDigest = g.Key, Num = kv.Key, Tag = f.FullName });
                        }
                    }
                    if (grp > 400) break;
                }
            return rows;
        }
        static readonly string[] SkipDirs = { "AppData", "OneDrive - ", "$Recycle.Bin" };
        /// Walks the user profile (not AppData), skipping links and unreadable folders.
        public static IEnumerable<FileInfo> UserFiles(Func<bool> cancel)
        {
            return UserFilesAt(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), cancel);
        }
        internal static IEnumerable<FileInfo> UserFilesAt(string root, Func<bool> cancel)
        {
            if (string.IsNullOrEmpty(root) || RecoveryPathProtected(root) ||
                !WithPlainDirectory(root, null, id => true)) yield break;
            var stack = new Stack<string>(); stack.Push(root);
            while (stack.Count > 0)
            {
                if (cancel()) yield break;
                var d = stack.Pop(); DirectoryInfo di; FileInfo[] files = null; DirectoryInfo[] subs = null;
                try { di = new DirectoryInfo(d); files = di.GetFiles(); subs = di.GetDirectories(); } catch { continue; }
                foreach (var f in files) if ((f.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) == 0) yield return f;
                foreach (var s in subs)
                {
                    if ((s.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0 || RecoveryNameInPath(s.FullName)) continue;
                    if (StringComparer.OrdinalIgnoreCase.Equals(d, root) &&
                        (StringComparer.OrdinalIgnoreCase.Equals(s.Name, "AppData") || s.Name.StartsWith(".", StringComparison.Ordinal))) continue;
                    stack.Push(s.FullName);
                }
            }
        }
        // A directory tree is eligible only if every inspected entry is a
        // normal directory. Unknown, hidden, system or redirected entries
        // are not evidence that a tree is empty.
        const FileAttributes UnsafeEmptyDirectory = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden;
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string fileName, uint access, uint share,
            IntPtr securityAttributes, uint creation, uint flags, IntPtr template);
        static bool TryEmptyDirectoryIdentity(string path, out DuplicateFileIdentity id)
        {
            id = default(DuplicateFileIdentity);
            try
            {
                if (!PlainEmptyDirectory(path)) return false;
                // READ_ATTRIBUTES, read/write/delete sharing, OPEN_EXISTING,
                // BACKUP_SEMANTICS (directory) and OPEN_REPARSE_POINT (leaf).
                using (var handle = CreateFileW(path, 0x80u, 0x7u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero))
                    return !handle.IsInvalid && GetFileInformationByHandleEx(handle, FileIdInfo, out id,
                        (uint)Marshal.SizeOf(typeof(DuplicateFileIdentity))) && (id.FileIdLow != 0 || id.FileIdHigh != 0) &&
                        PlainEmptyDirectory(path);
            }
            catch { return false; }
        }
        static string NormalizeEmptyPath(string path)
        {
            if (!HasDriveAbsolutePath(path)) return null;
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            return HasDriveAbsolutePath(full) ? full : null;
        }
        static bool EmptyScopeAllows(string root, string path)
        {
            if (root == null || path == null || RecoveryPathProtected(root) || RecoveryPathProtected(path) || !path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                !PlainEmptyDirectory(root)) return false;
            var parts = path.Substring(root.Length + 1).Split(Path.DirectorySeparatorChar);
            if (parts.Length == 0 || StringComparer.OrdinalIgnoreCase.Equals(parts[0], "AppData") ||
                parts[0].StartsWith(".", StringComparison.Ordinal)) return false;
            var current = root;
            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part)) return false;
                current = Path.Combine(current, part);
                var attrs = File.GetAttributes(current);
                if ((attrs & FileAttributes.Directory) == 0 || (attrs & UnsafeEmptyDirectory) != 0) return false;
            }
            return true;
        }
        static bool PlainEmptyDirectory(string path)
        {
            // Walk ancestors from the drive root down, so a redirected
            // ancestor is rejected before querying the child path.
            var dir = new DirectoryInfo(path);
            if (dir.Parent == null) return false;
            var ancestors = new Stack<string>();
            for (var parent = dir.Parent; parent != null; parent = parent.Parent) ancestors.Push(parent.FullName);
            while (ancestors.Count != 0)
            {
                var parentAttrs = File.GetAttributes(ancestors.Pop());
                if ((parentAttrs & FileAttributes.Directory) == 0 || (parentAttrs & FileAttributes.ReparsePoint) != 0) return false;
            }
            var attrs = File.GetAttributes(dir.FullName);
            return (attrs & FileAttributes.Directory) != 0 && (attrs & UnsafeEmptyDirectory) == 0;
        }
        internal static bool IsEmptyFolderTree(string path, Func<bool> cancel, int maxDirectories = 10000)
        {
            if (!HasDriveAbsolutePath(path) || cancel == null || maxDirectories < 1 || RecoveryPathProtected(path)) return false;
            try
            {
                var pending = new Stack<string>();
                pending.Push(Path.GetFullPath(path));
                int scheduled = 1;
                while (pending.Count != 0)
                {
                    if (cancel()) return false;
                    var current = pending.Pop();
                    if (!PlainEmptyDirectory(current) || RecoveryNameInPath(current)) return false;
                    // Top-directory-only enumeration, never recursive walking.
                    foreach (var entry in Directory.EnumerateFileSystemEntries(current))
                    {
                        if (cancel()) return false;
                        var attrs = File.GetAttributes(entry);
                        if ((attrs & FileAttributes.Directory) == 0 || (attrs & UnsafeEmptyDirectory) != 0 ||
                            scheduled >= maxDirectories) return false;
                        pending.Push(entry);
                        scheduled++;
                    }
                }
                return !cancel();
            }
            catch { return false; }
        }
        // Each discovered directory is processed once, under a single
        // scan-wide budget. A skipped or unknown child disqualifies its
        // ancestors, but verified empty sibling trees can still be offered.
        sealed class EmptyScanNode
        {
            internal string Path;
            internal EmptyScanNode Parent;
            internal bool Empty = true;
        }
        internal static List<ModRow> FindEmptyFolderRows(string root, Func<bool> cancel, int maxDirectories = 10000, int maxRows = 2000, int maxEntries = 100000)
        {
            var rows = new List<ModRow>();
            if (!HasDriveAbsolutePath(root) || cancel == null || maxDirectories < 1 || maxRows < 1 || maxEntries < 1 || cancel()) return rows;
            try
            {
                root = NormalizeEmptyPath(root);
                DuplicateFileIdentity scopeIdentity;
                if (root == null || RecoveryPathProtected(root) || !TryEmptyDirectoryIdentity(root, out scopeIdentity)) return rows;
                var rootNode = new EmptyScanNode { Path = root };
                var nodes = new List<EmptyScanNode> { rootNode };
                var pending = new Stack<EmptyScanNode>();
                pending.Push(rootNode);
                int examined = 0;
                while (pending.Count != 0)
                {
                    if (cancel()) return new List<ModRow>();
                    var current = pending.Pop();
                    try
                    {
                        if (!PlainEmptyDirectory(current.Path)) { current.Empty = false; continue; }
                        foreach (var entry in Directory.EnumerateFileSystemEntries(current.Path))
                        {
                            if (cancel() || examined >= maxEntries) return new List<ModRow>();
                            examined++;
                            var name = Path.GetFileName(entry);
                            if (RecoveryNameInPath(entry) || (current == rootNode && (StringComparer.OrdinalIgnoreCase.Equals(name, "AppData") || name.StartsWith(".", StringComparison.Ordinal))))
                            {
                                current.Empty = false;
                                continue;
                            }
                            var attrs = File.GetAttributes(entry);
                            if ((attrs & FileAttributes.Directory) == 0 || (attrs & UnsafeEmptyDirectory) != 0)
                            {
                                current.Empty = false;
                                continue;
                            }
                            if (nodes.Count >= maxDirectories) return new List<ModRow>();
                            var child = new EmptyScanNode { Path = entry, Parent = current };
                            nodes.Add(child);
                            pending.Push(child);
                        }
                    }
                    catch { current.Empty = false; } // Inaccessible entry/tree is unknown, not empty.
                }
                // Children are appended after their parents; reverse order
                // propagates any nonempty/unknown descendant exactly once.
                for (int index = nodes.Count - 1; index > 0; index--)
                {
                    if (cancel()) return new List<ModRow>();
                    var node = nodes[index];
                    if (!node.Empty) node.Parent.Empty = false;
                }
                foreach (var node in nodes)
                {
                    if (cancel()) return new List<ModRow>();
                    if (rows.Count >= maxRows) break;
                    if (node == rootNode || !node.Empty || (node.Parent != rootNode && node.Parent.Empty)) continue;
                    try
                    {
                        var candidatePath = NormalizeEmptyPath(node.Path);
                        DuplicateFileIdentity candidateIdentity;
                        if (!EmptyScopeAllows(root, candidatePath) || !TryEmptyDirectoryIdentity(candidatePath, out candidateIdentity)) continue;
                        var di = new DirectoryInfo(candidatePath);
                        rows.Add(new ModRow { C0 = di.Name, C1 = di.Parent.FullName, C2 = di.CreationTime.ToString("d MMM yyyy"), Tag = candidatePath,
                            EmptyFolderScopePath = root, EmptyFolderSnapshotPath = candidatePath,
                            EmptyFolderScopeId = scopeIdentity, EmptyFolderId = candidateIdentity });
                    }
                    catch { } // Do not offer results whose metadata is unavailable.
                }
                DuplicateFileIdentity currentScope;
                return cancel() || !TryEmptyDirectoryIdentity(root, out currentScope) || !SameDuplicateIdentity(scopeIdentity, currentScope)
                    ? new List<ModRow>() : rows;
            }
            catch { return new List<ModRow>(); }
        }
        // Empty Folders is scan-only until an atomic, safe directory action exists.
        internal static bool RecycleEmptyFolderNative(string root, ModRow row, Action<string> diagnostic = null)
        {
            return false;
        }
#if KEMAS_ENGINE_TESTS
        // Preserve historical native handoff regressions on synthetic fixtures.
        // Not compiled into either shipping edition or the UI preview executable.
        internal static bool VerifyLegacyEmptyFolderNative(string root, ModRow row, Action<string> diagnostic = null)
        {
            return RecycleEmptyFolderCore(root, row, (paths, validate) => RecycleGuarded(paths, diagnostic, null, validate));
        }
#endif
        // Non-destructive engine test seam, shares the same scope/identity checks.
        internal static bool RecycleEmptyFolder(string root, ModRow row, Func<IEnumerable<string>, bool> recycle)
        {
            if (recycle == null) return false;
            return RecycleEmptyFolderCore(root, row, (paths, validate) => recycle(paths));
        }
        static bool RecycleEmptyFolderCore(string root, ModRow row, Func<IEnumerable<string>, Func<string, bool>, bool> recycle)
        {
            if (row == null || !row.CanSelect || !row.Sel || recycle == null) return false;
            try
            {
                root = NormalizeEmptyPath(root);
                var path = NormalizeEmptyPath(row.Tag as string);
                if (root == null || path == null || !StringComparer.OrdinalIgnoreCase.Equals(root, row.EmptyFolderScopePath) ||
                    !StringComparer.OrdinalIgnoreCase.Equals(path, row.EmptyFolderSnapshotPath)) return false;
                var expectedRoot = row.EmptyFolderScopeId;
                var expectedPath = row.EmptyFolderId;
                Func<string, bool> validate = candidate =>
                {
                    try
                    {
                        DuplicateFileIdentity scopeId, candidateId;
                        return StringComparer.OrdinalIgnoreCase.Equals(candidate, path) &&
                            EmptyScopeAllows(root, path) &&
                            TryEmptyDirectoryIdentity(root, out scopeId) && SameDuplicateIdentity(expectedRoot, scopeId) &&
                            TryEmptyDirectoryIdentity(path, out candidateId) && SameDuplicateIdentity(expectedPath, candidateId) &&
                            IsEmptyFolderTree(path, () => false);
                    }
                    catch { return false; }
                };
                // Recheck at native parsing and PreDeleteItem as well as here.
                // The final Shell move remains path-based, not atomic with
                // these checks, so do not promise safety after that callback.
                return validate(path) && recycle(new[] { path }, validate);
            }
            catch { return false; }
        }
        // These are the existing browser/deep-app cache names, not arbitrary
        // application data. CacheStorage is only recognized under Service Worker.
        static readonly HashSet<string> CacheLeafNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Cache", "Code Cache", "GPUCache", "CachedData", "ShaderCache", "GrShaderCache", "DawnCache", "INetCache", "cache2" };
        static bool ProtectedCacheRoot(string path)
        {
            if (path == null || RecoveryPathProtected(path)) return true;
            foreach (var folder in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.System,
                Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
                Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
            {
                if (StringComparer.OrdinalIgnoreCase.Equals(path, NormalizeEmptyPath(Environment.GetFolderPath(folder)))) return true;
            }
            return false;
        }
        static bool CacheScopeAllows(string path, IEnumerable<string> allowedRoots)
        {
            if (path == null || allowedRoots == null || ProtectedCacheRoot(path)) return false;
            var name = Path.GetFileName(path);
            if (!CacheLeafNames.Contains(name) &&
                !(StringComparer.OrdinalIgnoreCase.Equals(name, "CacheStorage") &&
                StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "Service Worker"))) return false;
            foreach (var supplied in allowedRoots)
            {
                var scope = NormalizeEmptyPath(supplied);
                if (scope == null || !path.StartsWith(scope + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    !PlainEmptyDirectory(scope)) continue;
                var parts = path.Substring(scope.Length + 1).Split(Path.DirectorySeparatorChar);
                if (parts.Length < 2 || StringComparer.OrdinalIgnoreCase.Equals(parts[0], "Temp") ||
                    StringComparer.OrdinalIgnoreCase.Equals(parts[0], "Packages")) continue;
                var current = scope;
                bool safe = true;
                foreach (var part in parts)
                {
                    current = Path.Combine(current, part);
                    if (!PlainEmptyDirectory(current)) { safe = false; break; }
                }
                if (safe) return true;
            }
            return false;
        }
        // Discovery is read-only; validate every path component before
        // enumerating a directory. The supplied scope itself is not a candidate.
        static bool CacheDiscoveryDirectory(string scope, string path)
        {
            try
            {
                if (scope == null || path == null || RecoveryNameInPath(path) || RecoveryPathProtected(scope) || !PlainEmptyDirectory(scope)) return false;
                if (StringComparer.OrdinalIgnoreCase.Equals(scope, path)) return true;
                if (!path.StartsWith(scope + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
                var parts = path.Substring(scope.Length + 1).Split(Path.DirectorySeparatorChar);
                if (parts.Length == 0 || StringComparer.OrdinalIgnoreCase.Equals(parts[0], "Temp") ||
                    StringComparer.OrdinalIgnoreCase.Equals(parts[0], "Packages")) return false;
                var current = scope;
                foreach (var name in parts)
                {
                    current = Path.Combine(current, name);
                    if (!PlainEmptyDirectory(current)) return false;
                }
                return true;
            }
            catch { return false; }
        }
        static bool IsDeepCacheLeaf(string path)
        {
            var name = Path.GetFileName(path);
            return (CacheLeafNames.Contains(name) && !StringComparer.OrdinalIgnoreCase.Equals(name, "cache2")) ||
                (StringComparer.OrdinalIgnoreCase.Equals(name, "CacheStorage") &&
                 StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "Service Worker"));
        }
        internal static List<Tuple<string, string>> DiscoverDeepCaches(IEnumerable<string> roots, Func<bool> cancel, int maxEntries = 100000)
        {
            var result = new List<Tuple<string, string>>();
            if (roots == null || cancel == null || maxEntries < 1 || cancel()) return result;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var offered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int examined = 0;
            foreach (var supplied in roots)
            {
                if (cancel()) return new List<Tuple<string, string>>();
                string scope;
                try { scope = NormalizeEmptyPath(supplied); } catch { continue; }
                if (!CacheDiscoveryDirectory(scope, scope)) continue;
                // Depth 0 = scope itself; preserve the former app traversal depth.
                var pending = new Stack<Tuple<string, int, string>>();
                pending.Push(Tuple.Create(scope, 0, ""));
                while (pending.Count > 0)
                {
                    if (cancel()) return new List<Tuple<string, string>>();
                    var current = pending.Pop();
                    if (!visited.Add(current.Item1) || !CacheDiscoveryDirectory(scope, current.Item1)) continue;
                    try
                    {
                        foreach (var entry in Directory.EnumerateFileSystemEntries(current.Item1))
                        {
                            if (cancel() || examined >= maxEntries) return new List<Tuple<string, string>>();
                            examined++;
                            if (!CacheDiscoveryDirectory(scope, entry)) continue;
                            var app = current.Item2 == 0 ? Path.GetFileName(entry) : current.Item3;
                            if (current.Item2 > 0 && IsDeepCacheLeaf(entry))
                            {
                                if (CacheScopeAllows(entry, new[]{scope}) && offered.Add(entry)) result.Add(Tuple.Create(app, entry));
                            }
                            else if (current.Item2 < 5) pending.Push(Tuple.Create(entry, current.Item2 + 1, app));
                        }
                    }
                    catch { } // Skip inaccessible branches, not their checks.
                }
            }
            return cancel() ? new List<Tuple<string, string>>() : result;
        }
        internal static List<string> DiscoverBrowserCaches(string browserRoot, IEnumerable<string> roots, Func<bool> cancel, int maxEntries = 100000)
        {
            var result = new List<string>();
            if (roots == null || cancel == null || maxEntries < 1 || cancel()) return result;
            try
            {
                browserRoot = NormalizeEmptyPath(browserRoot);
                var scopes = roots.Select(NormalizeEmptyPath).Where(x => x != null).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var scope = scopes.FirstOrDefault(x => !StringComparer.OrdinalIgnoreCase.Equals(x, browserRoot) &&
                    CacheDiscoveryDirectory(x, browserRoot));
                if (scope == null) return result;
                var offered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int examined = 0;
                Func<string, bool> offer = path =>
                {
                    if (cancel() || examined >= maxEntries) return false;
                    examined++;
                    if (CacheDiscoveryDirectory(scope, path) && CacheScopeAllows(path, new[]{scope}) && offered.Add(path)) result.Add(path);
                    return true;
                };
                foreach (var profile in Directory.EnumerateFileSystemEntries(browserRoot))
                {
                    if (cancel() || examined >= maxEntries) return new List<string>();
                    examined++;
                    if (!CacheDiscoveryDirectory(scope, profile)) continue;
                    foreach (var name in new[] { "Cache", "Code Cache", "GPUCache", "cache2", "Service Worker\\CacheStorage" })
                        if (!offer(Path.Combine(profile, name))) return new List<string>();
                }
                foreach (var name in new[] { "Cache", "Code Cache", "GPUCache" })
                    if (!offer(Path.Combine(browserRoot, name))) return new List<string>();
                return cancel() ? new List<string>() : result;
            }
            catch { return new List<string>(); }
        }
        internal sealed class CacheItem
        {
            internal string Path;
            internal DuplicateFileIdentity Id;
            internal bool Directory;
            internal long Bytes, Written;
            internal string DirectDigest;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct CacheHandleInfo
        {
            internal uint Attributes;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, out CacheHandleInfo info);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, int infoClass, ref byte info, uint size);
        static bool ReadCacheHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string path, out CacheItem item, out CacheHandleInfo info)
        {
            item = null;
            info = default(CacheHandleInfo);
            DuplicateFileIdentity identity;
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out info) ||
                !GetFileInformationByHandleEx(handle, FileIdInfo, out identity, (uint)Marshal.SizeOf(typeof(DuplicateFileIdentity))) ||
                (identity.FileIdLow == 0 && identity.FileIdHigh == 0)) return false;
            var attrs = (FileAttributes)info.Attributes;
            bool directory = (attrs & FileAttributes.Directory) != 0;
            if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0 ||
                (directory && (attrs & FileAttributes.Hidden) != 0)) return false;
            long size = ((long)info.SizeHigh << 32) | info.SizeLow;
            if (size < 0) return false;
            item = new CacheItem { Path = path, Id = identity, Directory = directory, Bytes = directory ? 0 : size,
                Written = ((long)info.Written.dwHighDateTime << 32) | (uint)info.Written.dwLowDateTime };
            return true;
        }
        static bool TryReadCacheItem(string path, out CacheItem item)
        {
            item = null;
            // Check ancestors before opening any child, and do not follow a
            // reparse-point leaf even if it appears during the open.
            var parent = Path.GetDirectoryName(path);
            if (parent == null || RecoveryNameInPath(path) || !PlainEmptyDirectory(parent)) return false;
            using (var handle = CreateFileW(path, 0x80u, 0x7u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero))
            {
                CacheHandleInfo info;
                return !RecoveryHandleProtected(handle) && ReadCacheHandle(handle, path, out item, out info);
            }
        }
        // Explicit Cleaner files have known providers but no cache-root naming
        // convention. Pin their plain ancestors root-first, including hidden
        // directories such as AppData, then inspect the leaf without following it.
        // Root identity for standard Cleaner folder providers. Keep every
        // plain ancestor and the selected root open without delete sharing
        // during the measurement/action; child entries are a separate gate.
        internal static bool WithPlainDirectory(string path, DuplicateFileIdentity? expected, Func<DuplicateFileIdentity, bool> work,
            Dictionary<string, DuplicateFileIdentity> observed = null)
        {
            var held = new List<Microsoft.Win32.SafeHandles.SafeFileHandle>();
            try
            {
                if (!HasDriveAbsolutePath(path) || work == null) return false;
                path = Path.GetFullPath(path);
                var chain = new Stack<string>();
                for (var parent = path; !string.IsNullOrEmpty(parent); parent = Path.GetDirectoryName(parent))
                    chain.Push(parent);
                DuplicateFileIdentity identity = default(DuplicateFileIdentity);
                while (chain.Count != 0)
                {
                    var component = chain.Pop();
                    var handle = CreateFileW(component, 0x80u, 0x3u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero);
                    held.Add(handle);
                    CacheHandleInfo info;
                    if (handle.IsInvalid || !GetFileInformationByHandle(handle, out info) ||
                        (info.Attributes & (uint)FileAttributes.Directory) == 0 ||
                        (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0) return false;
                    DuplicateFileIdentity previous = default(DuplicateFileIdentity);
                    bool known = observed != null && observed.TryGetValue(component, out previous);
                    if (chain.Count == 0 || known)
                    {
                        if (!GetFileInformationByHandleEx(handle, FileIdInfo, out identity, (uint)Marshal.SizeOf(typeof(DuplicateFileIdentity))) ||
                            (identity.FileIdLow == 0 && identity.FileIdHigh == 0) ||
                            (known && !SameDuplicateIdentity(previous, identity))) return false;
                    }
                }
                return (!expected.HasValue || SameDuplicateIdentity(expected.Value, identity)) && work(identity);
            }
            catch { return false; }
            finally { foreach (var handle in held) handle.Dispose(); }
        }
        // Caller holds the verified parent chain. Never delete an unmeasured
        // directory or use recursive removal; the OS refuses nonempty deletion.
        internal static bool DeleteMeasuredEmptyDirectory(string path, DuplicateFileIdentity expected,
            Dictionary<string, DuplicateFileIdentity> observed, Func<bool> cancelled)
        {
            try
            {
                bool empty = false;
                if (RecoveryPathProtected(path)) return false;
                if (!WithPlainDirectory(path, expected, id =>
                {
                    empty = !Directory.EnumerateFileSystemEntries(path).Any();
                    return true;
                }, observed)) return false;
                if (!empty) return true; // recent/protected/late children stay
                if (cancelled != null && cancelled()) return false;
                using (var handle = CreateFileW(path, 0x10080u, 0u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero))
                {
                    CacheHandleInfo info;
                    DuplicateFileIdentity identity;
                    if (handle.IsInvalid || RecoveryHandleProtected(handle) || !GetFileInformationByHandle(handle, out info) ||
                        (info.Attributes & (uint)FileAttributes.Directory) == 0 ||
                        (info.Attributes & (uint)(FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0 ||
                        !GetFileInformationByHandleEx(handle, FileIdInfo, out identity, (uint)Marshal.SizeOf(typeof(DuplicateFileIdentity))) ||
                        !SameDuplicateIdentity(identity, expected) || (cancelled != null && cancelled())) return false;
                    byte delete = 1;
                    return SetFileInformationByHandle(handle, 4 /* FileDispositionInfo */, ref delete, 1u);
                }
            }
            catch { return false; }
        }
        internal static bool TryReadDirectItem(string path, out CacheItem item, bool fingerprint = false, Func<bool> cancelled = null)
        {
            return AccessDirectItem(path, null, out item, fingerprint, cancelled);
        }
        internal static bool DeleteDirectItem(CacheItem expected, Func<bool> cancelled = null)
        {
            CacheItem ignored;
            return expected != null && !string.IsNullOrEmpty(expected.DirectDigest) &&
                AccessDirectItem(expected.Path, expected, out ignored, true, cancelled);
        }
        static bool AccessDirectItem(string path, CacheItem expected, out CacheItem item, bool fingerprint, Func<bool> cancelled)
        {
            item = null;
            var held = new List<Microsoft.Win32.SafeHandles.SafeFileHandle>();
            try
            {
                if (!HasDriveAbsolutePath(path)) return false;
                path = Path.GetFullPath(path);
                if (RecoveryNameInPath(path)) return false;
                var parents = new Stack<string>();
                for (var parent = Path.GetDirectoryName(path); !string.IsNullOrEmpty(parent); parent = Path.GetDirectoryName(parent))
                    parents.Push(parent);
                if (parents.Count == 0) return false;
                while (parents.Count != 0)
                {
                    var handle = CreateFileW(parents.Pop(), 0x80u, 0x3u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero);
                    held.Add(handle);
                    CacheHandleInfo info;
                    if (handle.IsInvalid || !GetFileInformationByHandle(handle, out info) ||
                        (info.Attributes & (uint)FileAttributes.Directory) == 0 ||
                        (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0) return false;
                }
                // Ordinary scan size reads metadata only. A Clean invocation
                // fingerprints its measured contents with write/delete sharing
                // denied, then hashes again on the exclusive DELETE handle.
                if (cancelled != null && cancelled()) return false;
                uint access = 0x80u | (fingerprint ? 0x80000000u : 0u) | (expected == null ? 0u : 0x10000u);
                uint share = expected != null ? 0u : fingerprint ? 1u : 7u;
                using (var handle = CreateFileW(path, access, share, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero))
                {
                    CacheHandleInfo info;
                    if (RecoveryHandleProtected(handle) || !ReadCacheHandle(handle, path, out item, out info) || item.Directory) return false;
                    if (!fingerprint) return expected == null;
                    if (expected != null && (!SameDuplicateIdentity(expected.Id, item.Id) || expected.Bytes != item.Bytes ||
                        expected.Written != item.Written || info.Links != 1 ||
                        (info.Attributes & (uint)FileAttributes.ReadOnly) != 0)) return false;
                    using (var stream = new FileStream(handle, FileAccess.Read, 64 * 1024, false))
                    using (var sha = SHA256.Create())
                    {
                        var buffer = new byte[64 * 1024];
                        long read = 0;
                        int count;
                        while (true)
                        {
                            if (cancelled != null && cancelled()) return false;
                            count = stream.Read(buffer, 0, buffer.Length);
                            if (count == 0) break;
                            read += count;
                            if (read > item.Bytes) return false;
                            sha.TransformBlock(buffer, 0, count, buffer, 0);
                        }
                        if (read != item.Bytes || (cancelled != null && cancelled())) return false;
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        item.DirectDigest = Convert.ToBase64String(sha.Hash);
                        if (expected == null) return true;
                        if (!StringComparer.Ordinal.Equals(expected.DirectDigest, item.DirectDigest) ||
                            (cancelled != null && cancelled())) return false;
                        byte delete = 1;
                        return SetFileInformationByHandle(handle, 4 /* FileDispositionInfo */, ref delete, 1u);
                    }
                }
            }
            catch { return false; }
            finally { foreach (var handle in held) handle.Dispose(); }
        }
        static bool TryCacheTree(string root, out List<CacheItem> entries)
        {
            entries = new List<CacheItem>();
            if (ProtectedCacheRoot(root) || !PlainEmptyDirectory(root)) return false;
            CacheItem rootItem;
            if (!TryReadCacheItem(root, out rootItem) || !rootItem.Directory) return false;
            entries.Add(rootItem);
            var pending = new Stack<CacheItem>();
            pending.Push(rootItem);
            while (pending.Count != 0)
            {
                var current = pending.Pop();
                CacheItem reopened;
                if (!TryReadCacheItem(current.Path, out reopened) || !reopened.Directory ||
                    !SameDuplicateIdentity(current.Id, reopened.Id)) return false;
                foreach (var path in Directory.EnumerateFileSystemEntries(current.Path))
                {
                    if (entries.Count >= 100000) return false;
                    CacheItem item;
                    if (!TryReadCacheItem(path, out item)) return false;
                    entries.Add(item);
                    if (item.Directory) pending.Push(item);
                }
            }
            return true;
        }
        public static long DirSize(string dir)
        {
            try
            {
                List<CacheItem> entries;
                return TryCacheTree(NormalizeEmptyPath(dir), out entries) ? entries.Sum(item => item.Bytes) : 0;
            }
            catch { return 0; }
        }
        static bool DeleteCacheItem(CacheItem item, string root, IEnumerable<string> allowedRoots, Dictionary<string, CacheItem> directories)
        {
            try
            {
                if (!CacheScopeAllows(root, allowedRoots) || RecoveryNameInPath(item.Path)) return false;
                // Keep the selected root and its known parent chain from being
                // renamed during this deletion; reject any changed identities.
                var chain = new Stack<CacheItem>();
                for (var parent = Path.GetDirectoryName(item.Path); !string.IsNullOrEmpty(parent); parent = Path.GetDirectoryName(parent))
                {
                    CacheItem expected;
                    if (!directories.TryGetValue(parent, out expected)) return false;
                    chain.Push(expected);
                    if (StringComparer.OrdinalIgnoreCase.Equals(parent, root)) break;
                }
                if (chain.Count == 0 || !StringComparer.OrdinalIgnoreCase.Equals(chain.Peek().Path, root)) return false;
                var held = new List<Microsoft.Win32.SafeHandles.SafeFileHandle>();
                try
                {
                    while (chain.Count != 0)
                    {
                        var expected = chain.Pop();
                        // Read attributes; permit read/write sharing, not delete
                        // sharing. Do not follow reparse-point leaves.
                        var parentHandle = CreateFileW(expected.Path, 0x80u, 0x3u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero);
                        held.Add(parentHandle);
                        CacheItem actual;
                        CacheHandleInfo parentInfo;
                        if (!ReadCacheHandle(parentHandle, expected.Path, out actual, out parentInfo) || !actual.Directory ||
                            !SameDuplicateIdentity(expected.Id, actual.Id)) return false;
                    }
                    // Existing cache deletion only: exclusive handle with DELETE
                    // and READ_ATTRIBUTES, no reparse traversal or attribute reset.
                    // The OS refuses non-empty directory deletion; no recursion.
                    using (var handle = CreateFileW(item.Path, 0x10080u, 0u, IntPtr.Zero, 3u, 0x02200000u, IntPtr.Zero))
                    {
                        CacheItem actual;
                        CacheHandleInfo info;
                        if (RecoveryHandleProtected(handle) || !ReadCacheHandle(handle, item.Path, out actual, out info) || actual.Directory != item.Directory ||
                            !SameDuplicateIdentity(actual.Id, item.Id) || actual.Bytes != item.Bytes ||
                            (!actual.Directory && actual.Written != item.Written) ||
                            ((FileAttributes)info.Attributes & FileAttributes.ReadOnly) != 0 ||
                            (!actual.Directory && info.Links != 1)) return false;
                        byte delete = 1; // FILE_DISPOSITION_INFO BOOLEAN
                        if (!SetFileInformationByHandle(handle, 4 /* FileDispositionInfo */, ref delete, 1u)) return false;
                    }
                    return !File.Exists(item.Path) && !Directory.Exists(item.Path);
                }
                finally { foreach (var handle in held) handle.Dispose(); }
            }
            catch { return false; }
        }
        /// Deletes only verified contents of an allowed cache folder; files in
        /// use are skipped. Returns logical file bytes removed, not disk space.
        internal static ModRow CreateCacheRow(string path, IEnumerable<string> allowedRoots)
        {
            try
            {
                path = NormalizeEmptyPath(path);
                if (path == null || allowedRoots == null) return null;
                var scope = allowedRoots.Select(NormalizeEmptyPath).FirstOrDefault(x => x != null && CacheScopeAllows(path, new[]{x}));
                DuplicateFileIdentity scopeId, confirmedScope;
                List<CacheItem> entries;
                if (scope == null || !TryEmptyDirectoryIdentity(scope, out scopeId) || !TryCacheTree(path, out entries) ||
                    !TryEmptyDirectoryIdentity(scope, out confirmedScope) || !SameDuplicateIdentity(scopeId, confirmedScope)) return null;
                long bytes = entries.Sum(item => item.Bytes);
                return bytes <= 0 ? null : new ModRow { Tag = path, Num = bytes, CacheSnapshotPath = path,
                    CacheSnapshotScope = scope, CacheSnapshotScopeId = scopeId, CacheSnapshot = entries };
            }
            catch { return null; }
        }
        internal static long CleanCacheRow(ModRow row, IEnumerable<string> allowedRoots)
        {
            if (row == null || !row.CanSelect || !row.Sel || row.CacheSnapshot == null || allowedRoots == null) return 0;
            try
            {
                var root = NormalizeEmptyPath(row.Tag as string);
                var scope = row.CacheSnapshotScope;
                if (root == null || scope == null || !StringComparer.OrdinalIgnoreCase.Equals(root, row.CacheSnapshotPath) ||
                    !allowedRoots.Select(NormalizeEmptyPath).Any(x => StringComparer.OrdinalIgnoreCase.Equals(scope, x)) ||
                    !CacheScopeAllows(root, new[]{scope})) return 0;
                DuplicateFileIdentity scopeId;
                List<CacheItem> current;
                if (!TryEmptyDirectoryIdentity(scope, out scopeId) || !SameDuplicateIdentity(scopeId, row.CacheSnapshotScopeId) ||
                    !TryCacheTree(root, out current) || current.Count != row.CacheSnapshot.Count) return 0;
                var byPath = current.ToDictionary(item => item.Path, StringComparer.OrdinalIgnoreCase);
                foreach (var expected in row.CacheSnapshot)
                {
                    CacheItem actual;
                    if (!byPath.TryGetValue(expected.Path, out actual) || actual.Directory != expected.Directory ||
                        !SameDuplicateIdentity(actual.Id, expected.Id) || actual.Bytes != expected.Bytes ||
                        (!actual.Directory && actual.Written != expected.Written)) return 0;
                }
                // Operate on the scan's original entries, never on newly
                // enumerated entries. Per-entry handle checks still apply.
                return DeleteCacheEntries(root, new[]{scope}, row.CacheSnapshot);
            }
            catch { return 0; }
        }
        public static long EmptyDir(string dir)
        {
            return EmptyDir(dir, new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) });
        }
        internal static long EmptyDir(string dir, IEnumerable<string> allowedRoots)
        {
            try
            {
                var root = NormalizeEmptyPath(dir);
                var scopes = allowedRoots == null ? new string[0] : allowedRoots.ToArray();
                List<CacheItem> entries;
                if (!CacheScopeAllows(root, scopes) || !TryCacheTree(root, out entries)) return 0;
                return DeleteCacheEntries(root, scopes, entries);
            }
            catch { return 0; }
        }
        static long DeleteCacheEntries(string root, IEnumerable<string> scopes, List<CacheItem> entries)
        {
            long removed = 0;
            try
            {
                var directories = entries.Where(item => item.Directory).ToDictionary(item => item.Path, StringComparer.OrdinalIgnoreCase);
                foreach (var item in entries.Where(item => !item.Directory))
                    if (DeleteCacheItem(item, root, scopes, directories)) removed = checked(removed + item.Bytes);
                // Descendants were discovered after parents. Never delete root;
                // each directory is removed by handle only if already empty.
                for (int i = entries.Count - 1; i > 0; i--)
                    if (entries[i].Directory) DeleteCacheItem(entries[i], root, scopes, directories);
            }
            catch { }
            return removed;
        }
    }

    public static class Wmi
    {
        public static List<ManagementObject> Q(string scope, string query)
        {
            var r = new List<ManagementObject>();
            try { using (var s = new ManagementObjectSearcher(scope, query)) foreach (ManagementObject o in s.Get()) r.Add(o); } catch { }
            return r;
        }
        public static string S(ManagementObject o, string p) { try { var v = o[p]; return v == null ? "" : v.ToString().Trim(); } catch { return ""; } }
    }

    public partial class MainWin
    {
        static string Tx(string en, string ms) { return Settings.Current.Language == "ms" ? ms : en; }
        static bool IsAdmin() { try { return new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); } catch { return false; } }

        // ------------------------------------------------------------ module registry
        // id, icon, en, ms, group
        static readonly string[][] Mods =
        {
            new[] { "Health", "E95E", "PC Health", "Kesihatan PC", "ov" },
            new[] { "Timeline", "E81C", "Health Timeline", "Garis Masa Kesihatan", "ov" },
            new[] { "DeepApp", "E7B8", "Deep App Cleaner", "Pembersih Apps Mendalam", "cl" },
            new[] { "Dupes", "E8C8", "Duplicate Finder", "Pencari Pendua", "cl" },
            new[] { "Large", "E8B9", "Large File Finder", "Pencari Fail Besar", "cl" },
            new[] { "Empty", "E8D5", "Empty Folders", "Folder Kosong", "cl" },
            new[] { "Residual", "E8F1", "Residual Files", "Fail Sisa", "cl" },
            new[] { "Browser", "E774", "Browser Cleaner", "Pembersih Pelayar", "cl" },
            new[] { "Downloads", "E896", "Download Cleaner", "Pembersih Muat Turun", "cl" },
            new[] { "Perf", "E9D9", "Performance Monitor", "Pemantau Prestasi", "pf" },
            new[] { "Background", "E7C4", "Background Apps", "Apps Latar", "pf" },
            new[] { "Game", "E7FC", "Game Mode", "Mod Permainan", "pf" },
            new[] { "Profiles", "E945", "Optimization Profiles", "Profil Pengoptimuman", "pf" },
            new[] { "Battery", "E83F", "Battery Insights", "Maklumat Bateri", "pf" },
            new[] { "DiskHealth", "EDA2", "Disk Health", "Kesihatan Cakera", "st" },
            new[] { "Privacy", "E72E", "Privacy Audit", "Audit Privasi", "pr" },
            new[] { "WinHealth", "E83D", "Windows Health Check", "Semakan Kesihatan Windows", "pr" },
            new[] { "Network", "E968", "Network Diagnostics", "Diagnostik Rangkaian", "ut" },
            new[] { "Drivers", "E964", "Driver Information", "Maklumat Pemacu", "ut" },
            new[] { "SysInfo", "E7F4", "System Information", "Maklumat Sistem", "ut" },
            new[] { "Shredder", "E74D", "File Shredder", "Pemusnah Fail", "ut" },
            new[] { "Restore", "E777", "Backup & Restore", "Sandaran & Pemulihan", "ut" },
            new[] { "AllTools", "E8A5", "All tools", "Semua alat", "hub" },
            new[] { "HubClean", "E721", "Smart Scan", "Imbasan Pintar", "hub" },
            new[] { "HubPerf", "EC4A", "Performance", "Prestasi", "hub" },
            new[] { "HubStore", "EDA2", "Storage", "Storan", "hub" },
            new[] { "HubPriv", "E72E", "Privacy & Security", "Privasi & Keselamatan", "hub" },
            new[] { "HubUtil", "E90F", "Utilities", "Utiliti", "hub" },
        };
        readonly Dictionary<string, Grid> modPages = new Dictionary<string, Grid>();
        readonly List<Tuple<RadioButton, string, string>> modNavs = new List<Tuple<RadioButton, string, string>>();
        readonly List<Tuple<TextBlock, string, string>> grpLabels = new List<Tuple<TextBlock, string, string>>();
        public static string ModTitle(string id) { var m = Mods.FirstOrDefault(x => x[0] == id); return m == null ? id : Tx(m[2], m[3]); }

        void SetupModules()
        {
            var host = E<Grid>("Pages");
            foreach (var m in Mods)
            {
                var g = new Grid { Visibility = Visibility.Collapsed };
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                g.RowDefinitions.Add(new RowDefinition());
                host.Children.Add(g);
                el["Page" + m[0]] = g; modPages[m[0]] = g;
                var nav = new RadioButton { Style = (Style)W.FindResource("Nav"), Tag = Glyph(m[1]), Content = Tx(m[2], m[3]) };
                var id = m[0];
                nav.Checked += (s, e) => ShowPage("Nav" + id);
                el["Nav" + id] = nav;
                modNavs.Add(Tuple.Create(nav, m[2], m[3]));
            }
            BuildSidebar();
            DecoratePageHeaders();

        }

        void RefreshModuleTexts()
        {
            modBuilt.Clear();
            if (currentPage.Length > 4 && modPages.ContainsKey(currentPage.Substring(4))) ShowModule(currentPage.Substring(4));
            foreach (var n in modNavs) n.Item1.Content = Tx(n.Item2, n.Item3);
            foreach (var g in grpLabels) g.Item1.Text = Tx(g.Item2, g.Item3);
            RefreshSidebarTexts();
        }

        // ------------------------------------------------------------ page kit
        Grid curMod; string curModId;
        DispatcherTimer modTimer;
        readonly Dictionary<string, int> modGen = new Dictionary<string, int>();
        readonly Dictionary<string, DateTime> modBuilt = new Dictionary<string, DateTime>();
        // seconds a finished page stays valid when you come back to it (buttons like Scan / Test again always reload)
        static readonly Dictionary<string, int> ModTtl = new Dictionary<string, int>
        {
            { "Drivers", 600 }, { "SysInfo", 600 }, { "DiskHealth", 300 }, { "WinHealth", 300 }, { "Restore", 120 }, { "Health", 60 },
            { "Network", 120 }, { "Large", 600 }, { "Dupes", 600 }, { "Empty", 600 }, { "Downloads", 300 }, { "DeepApp", 300 },
            { "Residual", 600 }, { "Browser", 120 }, { "Background", 20 }, { "Battery", 30 }, { "Privacy", 60 }, { "Profiles", 30 },
        };

        /// Page header: category tile with a soft glow, title, one-line purpose, actions on the right.
        Grid ModBegin(string id, string sub, params Button[] buttons)
        {
            var g = modPages[id]; g.Children.Clear(); curMod = g; curModId = id;
            int gen; modGen.TryGetValue(id, out gen); modGen[id] = gen + 1;
            modBuilt.Remove(id);
            g.MaxWidth = 1240;
            var head = new Grid { Margin = new Thickness(0, 4, 0, 24) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var m = Mods.FirstOrDefault(x => x[0] == id);
            string hex = CatColor("Nav" + id);
            head.Children.Add(HeaderTile(m == null ? "E8A5" : m[1], hex));
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            sp.Children.Add(new TextBlock { Text = ModTitle(id), Style = (Style)W.FindResource("H1") });
            var st = new TextBlock { Text = sub, Style = (Style)W.FindResource("Sub"), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
            sp.Children.Add(st);
            Grid.SetColumn(sp, 1); head.Children.Add(sp);
            if (buttons.Length > 0)
            {
                var bp = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
                foreach (var button in buttons) { button.Margin = new Thickness(0, 0, 8, 6); bp.Children.Add(button); }
                Grid.SetRow(bp, 1); Grid.SetColumnSpan(bp, 2); head.Children.Add(bp);
            }
            g.Children.Add(head);
            if (!S.ReducedMotion) head.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 220));
            return g;
        }
        /// Category tile with a soft glow in the category colour: the first thing on every page header.
        static Grid HeaderTile(string glyph, string hex)
        {
            var tileHost = new Grid { Width = 52, Height = 52, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            Border tb; TextBlock ic;
            tileHost.Children.Add(NavTile(glyph, hex, 48, 21, out tb, out ic));
            return tileHost;
        }
        /// The pages written in XAML get the same header as the module pages: tile on the left of title and subtitle.
        void DecoratePageHeaders()
        {
            var h1Style = W.FindResource("H1");
            foreach (var page in new[] { "Clean", "Org", "Ram", "Startup", "Apps", "Doctor", "Map", "Recover", "Settings" })
            {
                TextBlock h1 = null;
                var stack = new Stack<object>(); stack.Push(E<FrameworkElement>("Page" + page));
                while (stack.Count > 0 && h1 == null)
                {
                    var o = stack.Pop(); var tb = o as TextBlock;
                    if (tb != null && tb.Style == h1Style) { h1 = tb; break; }
                    var d = o as DependencyObject; if (d == null) continue;
                    foreach (var ch in LogicalTreeHelper.GetChildren(d).Cast<object>().Reverse()) stack.Push(ch);
                }
                if (h1 == null) continue;
                var sp = h1.Parent as FrameworkElement; var host = sp == null ? null : sp.Parent as Panel;
                if (host == null) continue;
                int idx = host.Children.IndexOf(sp);
                string nav = "Nav" + page;
                var g = new Grid { Margin = sp.Margin, HorizontalAlignment = sp.HorizontalAlignment, VerticalAlignment = sp.VerticalAlignment };
                Grid.SetRow(g, Grid.GetRow(sp)); Grid.SetColumn(g, Grid.GetColumn(sp)); Grid.SetColumnSpan(g, Grid.GetColumnSpan(sp)); DockPanel.SetDock(g, DockPanel.GetDock(sp));
                host.Children.RemoveAt(idx);
                sp.Margin = new Thickness(0); sp.VerticalAlignment = VerticalAlignment.Center;
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(HeaderTile(NavGlyph(nav), page == "Settings" ? "#7D8BA5" : CatColor(nav)));
                Grid.SetColumn(sp, 1); Grid.SetRow(sp, 0); Grid.SetColumnSpan(sp, 1); g.Children.Add(sp);
                host.Children.Insert(idx, g);
            }
        }
        void ModBody(UIElement body)
        {
            foreach (var o in curMod.Children.OfType<UIElement>().Where(c => Grid.GetRow(c) == 1).ToList()) curMod.Children.Remove(o);
            Grid.SetRow(body, 1); curMod.Children.Add(body);
            var fe = body as FrameworkElement;
            if (fe == null || !"loading".Equals(fe.Tag)) modBuilt[curModId] = DateTime.Now;
            if (!S.ReducedMotion && fe != null && !"loading".Equals(fe.Tag))
            {
                var tt = new TranslateTransform(0, 8); fe.RenderTransform = tt;
                fe.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 240));
                tt.BeginAnimation(TranslateTransform.YProperty, Anim(8, 0, 300, new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }));
                StaggerIn(fe);
            }
        }
        /// Background load for a module page. The result is dropped if the page was rebuilt meanwhile.
        readonly Dictionary<string, int> modLoading = new Dictionary<string, int>();
        void ModLoad(string id, Action work, Action done)
        {
            int gen = modGen[id];
            int n; modLoading.TryGetValue(id, out n); modLoading[id] = n + 1;
            Bg(id, work, () =>
            {
                modLoading[id] = Math.Max(0, modLoading[id] - 1);
                if (!modGen.ContainsKey(id) || modGen[id] != gen) return;
                curMod = modPages[id]; curModId = id;
                done();
            });
        }
        bool ModFresh(string id)
        {
            int ttl; DateTime t;
            return ModTtl.TryGetValue(id, out ttl) && modBuilt.TryGetValue(id, out t) && (DateTime.Now - t).TotalSeconds < ttl && modPages[id].Children.Count > 1;
        }

        static readonly string[][] Palette = { new[] { "#3978F6", "#5BA8FF" }, new[] { "#8B78F6", "#C08BFF" }, new[] { "#43C6C0", "#3978F6" }, new[] { "#F4AE43", "#ED8F5B" }, new[] { "#27B77A", "#43C6C0" }, new[] { "#ED626B", "#F48FB1" } };
        static string[] ModColor(string id) { int i = Array.FindIndex(Mods, x => x[0] == id); return Palette[Math.Max(0, i) % Palette.Length]; }
        static Brush Grad(string[] c) { var b = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(c[0]), (Color)ColorConverter.ConvertFromString(c[1]), new Point(0, 0), new Point(1, 1)); b.Freeze(); return b; }
        static Border GradTile(string glyph, string[] c, double size, double font)
        {
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.28), Background = Grad(c), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = Glyph(glyph), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = font, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        }
        /// Ring chart: pct 0..100 with a centre value and caption.
        static Grid Donut(double pct, string[] c, string center, string caption, double size = 150)
        {
            var g = new Grid { Width = size, Height = size };
            double th = size * 0.09, r = (size - th) / 2;
            var track = new System.Windows.Shapes.Ellipse { Width = size - th, Height = size - th, StrokeThickness = th }; track.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TrackBrush");
            g.Children.Add(track);
            double v = Math.Max(0.5, Math.Min(99.9, pct)), a = (v / 100 * 360 - 90) * Math.PI / 180, cx = size / 2;
            var fig = new PathFigure { StartPoint = new Point(cx, th / 2) };
            fig.Segments.Add(new ArcSegment(new Point(cx + r * Math.Cos(a), cx + r * Math.Sin(a)), new Size(r, r), 0, v > 50, SweepDirection.Clockwise, true));
            var geo = new PathGeometry(); geo.Figures.Add(fig);
            g.Children.Add(new System.Windows.Shapes.Path { Data = geo, Stroke = Grad(c), StrokeThickness = th, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var t = new TextBlock { Text = center, FontSize = size * 0.22, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center }; t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var cp = new TextBlock { Text = caption, FontSize = Math.Max(10, size * 0.075), HorizontalAlignment = HorizontalAlignment.Center }; cp.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            sp.Children.Add(t); sp.Children.Add(cp); g.Children.Add(sp);
            return g;
        }
        UIElement DonutCard(double pct, string[] c, string center, string caption, string title, string detail)
        {
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(Donut(pct, c, center, caption, 130));
            var sp = new StackPanel { Margin = new Thickness(22, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Strong(title, 20)); var d = Muted(detail, 14); d.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(d);
            Grid.SetColumn(sp, 1); g.Children.Add(sp);
            var card = CardOf(g, 24); card.Margin = new Thickness(0, 0, 16, 16); return card;
        }
        Button Btn(string text, bool primary, Action onClick, bool danger = false)
        {
            var b = new Button { Content = text, Style = (Style)W.FindResource(danger ? "Danger" : primary ? "Primary" : "Ghost") };
            b.Click += (s, e) => onClick();
            return b;
        }
        Border CardOf(UIElement child, double pad = 20)
        {
            return new Border { Style = (Style)W.FindResource("Card"), Padding = new Thickness(pad, pad - 4, pad, pad - 4), Child = child };
        }
        /// Older callers passed pre-4.0 sizes; they are lifted once and then snapped onto the type scale.
        static double Ts(double s) { return TypeScale.Snap(s >= 10.5 && s <= 14.5 ? s + 1.5 : s); }
        TextBlock Muted(string t, double size = 12.5)
        {
            size = Ts(size);
            var tb = new TextBlock { Text = t, FontSize = size, TextWrapping = TextWrapping.Wrap };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush"); return tb;
        }
        TextBlock Strong(string t, double size = 14)
        {
            size = Ts(size);
            var tb = new TextBlock { Text = t, FontSize = size, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush"); return tb;
        }
        DataGrid Table(bool check, params string[] cols)
        {
            var dg = new DataGrid { SelectionMode = DataGridSelectionMode.Extended };
            if (check)
            {
                var f = new FrameworkElementFactory(typeof(CheckBox));
                f.SetBinding(ToggleButton.IsCheckedProperty, new Binding("Sel") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
                f.SetBinding(UIElement.IsEnabledProperty, new Binding("CanSelect") { Mode = BindingMode.OneWay });
                f.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                dg.Columns.Add(new DataGridTemplateColumn { CellTemplate = new DataTemplate { VisualTree = f }, Width = new DataGridLength(44) });
            }
            dg.RowHeight = 54; dg.FontSize = 14;
            for (int i = 0; i < cols.Length; i++)
            {
                var parts = cols[i].Split('|');
                bool pill = parts[0].StartsWith("!"); string head = pill ? parts[0].Substring(1) : parts[0];
                var width = parts.Length > 1 ? new DataGridLength(double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), DataGridLengthUnitType.Star) : new DataGridLength(1, DataGridLengthUnitType.Auto);
                if (i == 0)
                {
                    var sp = new FrameworkElementFactory(typeof(StackPanel)); sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
                    var tile = new FrameworkElementFactory(typeof(Border));
                    tile.SetValue(FrameworkElement.WidthProperty, 30.0); tile.SetValue(FrameworkElement.HeightProperty, 30.0); tile.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
                    tile.SetResourceReference(Border.BackgroundProperty, "SelectBrush"); tile.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
                    var gl = new FrameworkElementFactory(typeof(TextBlock)); gl.SetBinding(TextBlock.TextProperty, new Binding("Glyph"));
                    gl.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")); gl.SetValue(TextBlock.FontSizeProperty, 14.5); gl.SetResourceReference(TextBlock.ForegroundProperty, "CyanBrush");
                    gl.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center); gl.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                    tile.AppendChild(gl); sp.AppendChild(tile);
                    var tx = new FrameworkElementFactory(typeof(TextBlock)); tx.SetBinding(TextBlock.TextProperty, new Binding("C0")); tx.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
                    tx.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); tx.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
                    sp.AppendChild(tx);
                    dg.Columns.Add(new DataGridTemplateColumn { Header = head, CellTemplate = new DataTemplate { VisualTree = sp }, Width = width, SortMemberPath = "C0" });
                }
                else if (pill)
                {
                    var bd = new FrameworkElementFactory(typeof(Border)); bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(10)); bd.SetValue(Border.PaddingProperty, new Thickness(10, 3, 10, 3));
                    bd.SetBinding(Border.BackgroundProperty, new Binding("PillBg")); bd.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
                    var tx = new FrameworkElementFactory(typeof(TextBlock)); tx.SetBinding(TextBlock.TextProperty, new Binding("C" + i)); tx.SetBinding(TextBlock.ForegroundProperty, new Binding("PillFg"));
                    tx.SetValue(TextBlock.FontSizeProperty, 12.5); tx.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold); bd.AppendChild(tx);
                    dg.Columns.Add(new DataGridTemplateColumn { Header = head, CellTemplate = new DataTemplate { VisualTree = bd }, Width = width, SortMemberPath = "C" + i });
                    dg.Tag = i;
                }
                else dg.Columns.Add(new DataGridTextColumn { Header = head, Binding = new Binding("C" + i), IsReadOnly = true, Width = width });
            }
            return dg;
        }
        static readonly string[] GoodWords = { "Great", "Keadaan Baik", "Healthy", "Sihat", "Connected", "Bersambung", "Online", "Original", "Asal", "Good", "Baik", "On", "Hidup", "Safe", "Selamat" };
        /// Fills icon tiles and status pills for every row before the table is shown.
        void Decorate(DataGrid dg, string id)
        {
            var rows = dg.ItemsSource as System.Collections.IEnumerable; if (rows == null) return;
            var m = Mods.FirstOrDefault(x => x[0] == id); string glyph = m == null ? "E8A5" : m[1];
            int pc = dg.Tag is int ? (int)dg.Tag : -1, k = 0;
            foreach (ModRow r in rows)
            {
                if (r.Glyph == null) r.Glyph = Glyph(glyph);
                if (r.Tile == null) r.Tile = Grad(Palette[Math.Abs((r.C0 ?? "").GetHashCode()) % Palette.Length]);
                if (pc >= 0)
                {
                    string v = (string)typeof(ModRow).GetProperty("C" + pc).GetValue(r, null) ?? "";
                    bool good = GoodWords.Any(w => v.StartsWith(w, StringComparison.OrdinalIgnoreCase));
                    bool bad = v.IndexOf("Unhealthy", StringComparison.OrdinalIgnoreCase) >= 0 || v.IndexOf("Tidak sihat", StringComparison.OrdinalIgnoreCase) >= 0 || v.StartsWith("Off") || v.StartsWith("Mati");
                    var c = (Color)ColorConverter.ConvertFromString(good ? "#27B77A" : bad ? "#ED626B" : "#E0961F");
                    r.PillFg = new SolidColorBrush(c); r.PillBg = new SolidColorBrush(Color.FromArgb(0x24, c.R, c.G, c.B));
                }
                k++;
            }
        }
        Border TableCard(DataGrid dg, UIElement footer = null)
        {
            Decorate(dg, curModId);
            var dp = new DockPanel();
            if (footer != null) { DockPanel.SetDock(footer, Dock.Bottom); dp.Children.Add(footer); }
            dp.Children.Add(dg);
            return new Border { Style = (Style)W.FindResource("Card"), Padding = new Thickness(6), Child = dp };
        }
        UIElement Stat(string label, string value, string sub, string color)
        {
            // sentence case labels read calmer than ALL CAPS
            if (label.Length > 1 && label == label.ToUpperInvariant()) label = label.Substring(0, 1) + label.Substring(1).ToLowerInvariant();
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(26, 18, 26, 18) };
            var l = new TextBlock { Text = label, FontSize = 12.5, FontWeight = FontWeights.SemiBold }; l.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            var v = new TextBlock { Text = value, FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis }; v.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            sp.Children.Add(l); sp.Children.Add(v);
            if (!string.IsNullOrEmpty(sub)) { var m = Muted(sub, 12.5); m.TextTrimming = TextTrimming.CharacterEllipsis; m.TextWrapping = TextWrapping.NoWrap; sp.Children.Add(m); }
            return sp;
        }
        /// Related numbers share one panel with thin dividers (no card per number).
        Border Stats(int cols, params UIElement[] items)
        {
            var u = new UniformGrid { Columns = cols };
            for (int i = 0; i < items.Length; i++)
            {
                bool firstCol = i % cols == 0, firstRow = i < cols;
                var cell = new Border { BorderThickness = new Thickness(firstCol ? 0 : 1, firstRow ? 0 : 1, 0, 0), Child = items[i] };
                cell.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
                u.Children.Add(cell);
            }
            return new Border { Style = (Style)W.FindResource("Card"), Padding = new Thickness(0), Margin = new Thickness(0, 0, 0, 16), Child = u };
        }
        Grid Rows(params UIElement[] items)
        {
            var g = new Grid();
            for (int i = 0; i < items.Length; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = i == items.Length - 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                Grid.SetRow(items[i], i); g.Children.Add(items[i]);
            }
            return g;
        }
        /// Loading state: the page's shape in soft placeholder bars, gently pulsing, with what is being read.
        UIElement Loading(string t)
        {
            var sp = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 18) };
            var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = Hex("#3478F6"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            if (!S.ReducedMotion) dot.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, 0.25, TimeSpan.FromSeconds(0.7)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
            head.Children.Add(dot); var lt = Muted(t, 12.5); lt.TextWrapping = TextWrapping.NoWrap; head.Children.Add(lt);
            sp.Children.Add(head);
            var bars = new StackPanel();
            foreach (var w in new[] { 1.0, 0.82, 0.92, 0.66, 0.88 })
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 14) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition());
                var tile = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10) }; tile.SetResourceReference(Border.BackgroundProperty, "TrackBrush");
                row.Children.Add(tile);
                var lines = new StackPanel { Margin = new Thickness(14, 2, 0, 0) };
                var l1 = new Border { Height = 11, CornerRadius = new CornerRadius(5.5), HorizontalAlignment = HorizontalAlignment.Left }; l1.SetResourceReference(Border.BackgroundProperty, "TrackBrush");
                var l2 = new Border { Height = 9, CornerRadius = new CornerRadius(4.5), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0.7 }; l2.SetResourceReference(Border.BackgroundProperty, "TrackBrush");
                var ww = w;
                lines.SizeChanged += (s, e) => { l1.Width = Math.Max(40, e.NewSize.Width * 0.45 * ww); l2.Width = Math.Max(30, e.NewSize.Width * 0.7 * ww); };
                lines.Children.Add(l1); lines.Children.Add(l2);
                Grid.SetColumn(lines, 1); row.Children.Add(lines);
                bars.Children.Add(row);
            }
            if (!S.ReducedMotion) bars.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, 0.45, TimeSpan.FromSeconds(0.9)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever, EasingFunction = new System.Windows.Media.Animation.SineEase() });
            sp.Children.Add(bars);
            var card = CardOf(sp, 24); card.Tag = "loading"; card.VerticalAlignment = VerticalAlignment.Top;
            return card;
        }
        /// Empty state: icon, one sentence, one optional action.
        UIElement EmptyState(string glyph, string title, string detail, string action = null, Action onClick = null)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 40, 24, 40), MaxWidth = 420 };
            Border tb; TextBlock ic;
            var tile = NavTile(glyph, "#3478F6", 64, 26, out tb, out ic); tile.HorizontalAlignment = HorizontalAlignment.Center; sp.Children.Add(tile);
            var t = Strong(title, 17); t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 16, 0, 6); sp.Children.Add(t);
            var d = Muted(detail, 13); d.TextAlignment = TextAlignment.Center; sp.Children.Add(d);
            if (action != null) { var b = Btn(action, true, onClick); b.HorizontalAlignment = HorizontalAlignment.Center; b.Margin = new Thickness(0, 18, 0, 0); sp.Children.Add(b); }
            return CardOf(sp);
        }
        UIElement ErrorState(string what, Action retry)
        {
            return EmptyState("E783", Tx("Couldn't load this page", "Halaman ini tidak dapat dimuatkan"), what, retry == null ? null : Tx("Try again", "Cuba lagi"), retry);
        }
        UIElement CheckRow(string title, string detail, bool ok, string action = null, Action onClick = null)
        {
            var g = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var col = ok ? "#27B77A" : "#F4AE43";
            var tile = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = Hex(ok ? "#2227B77A" : "#26F4AE43"), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = Glyph(ok ? "E73E" : "E7BA"), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14.5, Foreground = Hex(col), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            g.Children.Add(tile);
            var mid = new StackPanel { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            mid.Children.Add(Strong(title, 13.5)); mid.Children.Add(Muted(detail, 12));
            Grid.SetColumn(mid, 1); g.Children.Add(mid);
            if (action != null) { var b = Btn(action, false, onClick); b.Height = 32; b.FontSize = 14; b.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(b, 2); g.Children.Add(b); }
            var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = g }; line.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            return line;
        }
        static void OpenPath(string p) { try { if (File.Exists(p)) Process.Start("explorer.exe", "/select,\"" + p + "\""); else Process.Start("explorer.exe", "\"" + p + "\""); } catch { } }
        static void OpenUri(string u) { try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch { } }
        static string Ago(DateTime t) { var d = DateTime.Now - t; return d.TotalDays >= 365 ? (int)(d.TotalDays / 365) + "y" : d.TotalDays >= 30 ? (int)(d.TotalDays / 30) + "mo" : (int)d.TotalDays + "d"; }

        void ShowModule(string id)
        {
            if (modTimer != null) { modTimer.Stop(); modTimer = null; }
            if (ModFresh(id)) return;      // came back within the page's lifetime: keep what is already on screen
            int busyN; if (modLoading.TryGetValue(id, out busyN) && busyN > 0 && modPages[id].Children.Count > 1 && id != "Game") return;   // still loading: let that finish instead of starting again
            switch (id)
            {
                case "Health": ModHealth(); break;
                case "Timeline": ModTimeline(); break;
                case "DeepApp": ModDeepApp(); break;
                case "Dupes": ModDupes(); break;
                case "Large": ModLarge(); break;
                case "Empty": ModEmpty(); break;
                case "Residual": ModResidual(); break;
                case "Browser": ModBrowser(); break;
                case "Downloads": ModDownloads(); break;
                case "Perf": ModPerf(); break;
                case "Background": ModBackground(); break;
                case "Game": ModGame(); break;
                case "Profiles": ModProfiles(); break;
                case "Battery": ModBattery(); break;
                case "DiskHealth": ModDiskHealth(); break;
                case "Privacy": ModPrivacy(); break;
                case "WinHealth": ModWinHealth(); break;
                case "Network": ModNetwork(); break;
                case "Drivers": ModDrivers(); break;
                case "SysInfo": ModSysInfo(); break;
                case "Shredder": ModShredder(); break;
                case "Restore": ModRestore(); break;
                default: ShowHub(id); break;
            }
        }

        // shared: a scan that fills a checkable table, with a Recycle Bin action
        void FileTable(string id, string sub, string scanText, string[] cols, Func<Func<bool>, List<ModRow>> scan, string actText, string confirmText, Func<List<ModRow>, int> act, bool selectAllDefault = false, Func<Button> extraAction = null, bool recoveryMove = false)
        {
            DataGrid dg = null; TextBlock foot = null;
            Action doScan = null;
            Action doAct = () =>
            {
                if (act == null || dg == null || dg.ItemsSource == null) return;
                var sel = ((List<ModRow>)dg.ItemsSource).Where(r => r.CanSelect && r.Sel).ToList();
                if (sel.Count == 0) { Toast(Tx("Tick the items first.", "Tandakan item dahulu."), "E7BA"); return; }
                long sz = sel.Sum(r => r.Num);
                int actionGen = modGen[id];
                Ask(actText + "?", string.Format(confirmText, sel.Count, Fmt.Size(sz)), actText, recoveryMove ? "E777" : "E74D", !recoveryMove, () =>
                {
                    int done = 0;
                    RunMaintenance(() => { }, () => { done = act(sel); }, () =>
                    {
                        if (recoveryMove)
                        {
                            // The durable recovery journal records actual moves.
                            // Quarantine uses storage; never log it as cleanup.
                            Toast(string.Format(Tx("{0} of {1} moves verified; {2} not confirmed. Check Recovery. No disk space freed.",
                                "{0} daripada {1} pemindahan disahkan; {2} belum disahkan. Semak Pemulihan. Tiada ruang cakera dibebaskan."),
                                done, sel.Count, sel.Count - done), done == sel.Count ? "E73E" : "E7BA");
                            int currentGen;
                            if (currentPage == "Page" + id && modGen.TryGetValue(id, out currentGen) && currentGen == actionGen) doScan();
                        }
                        else
                        {
                            Toast(string.Format(Tx("{0} of {1} done.", "{0} daripada {1} selesai."), done, sel.Count), "E73E");
                            History.Add("clean", ModTitle(id), string.Format(Tx("{0} items, {1}", "{0} item, {1}"), done, Fmt.Size(sz)), string.Join("\n", sel.Take(40).Select(r => r.C0 + "  " + Fmt.Size(r.Num))));
                            RefreshHistory();
                            doScan();
                        }
                    }, err =>
                    {
                        // A worker may have completed some actions before failing.
                        // Never report success or reuse the old selected snapshot.
                        dg = null;
                        int currentGen;
                        if (currentPage == "Page" + id && modGen.TryGetValue(id, out currentGen) && currentGen == actionGen) doScan();
                        Toast(Tx("The operation did not finish. Some files may have changed; check recovery and scan again before retrying.",
                            "Operasi tidak selesai. Sesetengah fail mungkin telah berubah; semak pemulihan dan imbas semula sebelum mencuba lagi."), "E916");
                    });
                });
            };
            doScan = () =>
            {
                dg = null; // no action on a stale scan while refreshing
                var scanButton = Btn(Tx("Scan", "Imbas"), false, () => doScan());
                var buttons = new List<Button> { scanButton };
                if (act != null) buttons.Add(Btn(actText, true, doAct));
                if (extraAction != null) buttons.Add(extraAction());
                ModBegin(id, sub, buttons.ToArray());
                ModBody(Loading(scanText));
                List<ModRow> rows = null;
                ModLoad(id, () => { rows = scan(() => false); }, () =>
                {
                    if (rows == null) rows = new List<ModRow>();
                    if (rows.Count == 0)
                    {
                        dg = null;
                        ModBody(EmptyState("E73E", act == null ? (id == "Dupes" ? Tx("No duplicates found", "Tiada pendua ditemui") : Tx("No folders found", "Tiada folder ditemui")) : Tx("Nothing to clean here", "Tiada apa untuk dibersihkan di sini"), string.Format(Tx("Checked at {0}. Scan again any time.", "Disemak pada {0}. Imbas semula bila-bila masa."), DateTime.Now.ToString("HH:mm")), Tx("Scan again", "Imbas semula"), () => doScan()));
                        return;
                    }
                    if (act != null && selectAllDefault) foreach (var r in rows) r.Sel = true;
                    dg = Table(act != null, cols); dg.ItemsSource = rows;
                    dg.MouseDoubleClick += (s, e) => { var r = dg.SelectedItem as ModRow; if (r != null && r.Tag is string) OpenPath((string)r.Tag); };
                    foot = Muted(act == null
                        ? string.Format(id == "Dupes"
                            ? Tx("{0} files found. Double-click a row to open its location. No files are moved.", "{0} fail ditemui. Klik dua kali untuk buka lokasi. Tiada fail dipindahkan.")
                            : Tx("{0} found. Double-click a row to open its location. No folders are removed.", "{0} ditemui. Klik dua kali untuk buka lokasi. Tiada folder dibuang."), rows.Count)
                        : string.Format(Tx("{0} found, {1} in total. Double-click a row to open its location.", "{0} ditemui, {1} keseluruhan. Klik dua kali untuk buka lokasi."), rows.Count, Fmt.Size(rows.Sum(r => r.Num))), 12);
                    foot.Margin = new Thickness(10, 8, 10, 6);
                    curMod = modPages[id];
                    var old = modPages[id].Children.OfType<UIElement>().Where(c => Grid.GetRow(c) == 1).ToList();
                    foreach (var o in old) modPages[id].Children.Remove(o);
                    ModBody(TableCard(dg, foot));
                });
            };
            doScan();
        }

        // ============================================================ CLEANUP
        void ModLarge()
        {
            FileTable("Large", Tx("Files over 100 MB in your personal folders, biggest first. Removed files go to the Recycle Bin.", "Fail melebihi 100 MB dalam folder peribadi, terbesar dahulu. Fail dibuang ke Tong Kitar Semula."),
                Tx("Looking for large files...", "Mencari fail besar..."),
                new[] { Tx("Name", "Nama") + "|3", Tx("Folder", "Folder") + "|4", Tx("Size", "Saiz"), Tx("Type", "Jenis"), Tx("Modified", "Diubah") },
                cancel =>
                {
                    var l = new List<ModRow>();
                    foreach (var f in FileOps.UserFiles(cancel)) { long len; try { len = f.Length; } catch { continue; } if (len >= 100L * 1024 * 1024) l.Add(new ModRow { C0 = f.Name, C1 = f.DirectoryName, C2 = Fmt.Size(len), C3 = f.Extension.TrimStart('.').ToUpperInvariant(), C4 = f.LastWriteTime.ToString("d MMM yyyy"), Num = len, Tag = f.FullName }); }
                    return l.OrderByDescending(r => r.Num).Take(300).ToList();
                }, Tx("Move to Recycle Bin", "Pindah ke Tong Kitar"), Tx("Move {0} files ({1}) to the Recycle Bin? You can restore them from there.", "Pindahkan {0} fail ({1}) ke Tong Kitar Semula? Boleh dipulihkan dari sana."),
                sel => sel.Count(r => FileOps.Recycle(new[] { (string)r.Tag })));
        }

        void ModDupes()
        {
            ModDupesAt(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }
        // Explicit root for synthetic Desktop/Store page verification.
        internal void ModDupesAt(string root)
        {
            FileTable("Dupes", Tx("Identical files: the oldest copy is protected. Select duplicates to move to KEMAS recovery; files stay on disk until restored.", "Fail serupa: salinan tertua dilindungi. Pilih pendua untuk dipindahkan ke pemulihan KEMAS; fail kekal pada cakera sehingga dipulihkan."),
                Tx("Comparing files...", "Membandingkan fail..."),
                new[] { Tx("Name", "Nama") + "|3", Tx("Folder", "Folder") + "|4", Tx("Size", "Saiz"), Tx("Group", "Kumpulan"), "!" + Tx("Copy", "Salinan") },
                cancel => FileOps.FindDuplicateRows(FileOps.UserFilesAt(root, cancel), cancel, Tx),
                Tx("Move to recovery", "Pindah ke pemulihan"),
                Tx("Move {0} selected duplicate files ({1} estimated) to KEMAS recovery? The oldest copy stays protected. Files stay on disk and can be restored. No disk space is freed.",
                    "Pindahkan {0} fail pendua terpilih (anggaran {1}) ke pemulihan KEMAS? Salinan tertua kekal dilindungi. Fail kekal pada cakera dan boleh dipulihkan. Tiada ruang cakera dibebaskan."),
                sel =>
                {
                    int moved = 0;
                    foreach (var row in sel)
                    {
                        if (cancelFlag) break;
                        if (FileOps.TryMoveUserDuplicate(root, row, Guid.NewGuid())) moved++;
                    }
                    return moved;
                }, false, () => Btn(Tx("Recovery", "Pemulihan"), false, () => ModDupesRecoveryAt(root)), true);
        }
        string DuplicateRecoveryStatus(FileOps.QuarantineState state)
        {
            switch (state)
            {
                case FileOps.QuarantineState.Recoverable: return Tx("Ready to restore", "Sedia dipulihkan");
                case FileOps.QuarantineState.OriginalOccupied: return Tx("Original path occupied", "Laluan asal telah diisi");
                case FileOps.QuarantineState.AtOriginal: return Tx("At original location", "Di lokasi asal");
                case FileOps.QuarantineState.OriginalParentUnavailable: return Tx("Original folder unavailable", "Folder asal tidak tersedia");
                case FileOps.QuarantineState.PayloadConflict: return Tx("Quarantined file changed or inaccessible", "Fail kuarantin berubah atau tidak boleh dicapai");
                case FileOps.QuarantineState.InvalidJournal: return Tx("Invalid recovery record", "Rekod pemulihan tidak sah");
                case FileOps.QuarantineState.OrphanPayload: return Tx("No recovery record", "Tiada rekod pemulihan");
                default: return Tx("Missing or unverified", "Hilang atau belum disahkan");
            }
        }
        internal void ModDupesRecoveryAt(string root)
        {
            DataGrid dg = null;
            int viewGen = 0;
            var restore = Btn(Tx("Restore selected", "Pulihkan pilihan"), true, () =>
            {
                var row = dg == null ? null : dg.SelectedItem as ModRow;
                var record = row == null ? null : row.Tag as FileOps.QuarantineRecord;
                if (record == null || record.State != FileOps.QuarantineState.Recoverable) return;
                Ask(Tx("Restore file?", "Pulihkan fail?"),
                    string.Format(Tx("Restore this file to its original location? Nothing will be overwritten if that location becomes occupied.\n\n{0}",
                        "Pulihkan fail ini ke lokasi asal? Tiada fail akan ditulis ganti jika lokasi itu telah diisi.\n\n{0}"), record.OriginalPath),
                    Tx("Restore", "Pulihkan"), "E777", false, () =>
                    {
                        bool restored = false;
                        RunMaintenance(() => { }, () => { restored = FileOps.TryRestoreUserQuarantine(root, record.Id); }, () =>
                        {
                            int currentGen;
                            if (currentPage == "PageDupes" && modGen.TryGetValue("Dupes", out currentGen) && currentGen == viewGen)
                                ModDupesRecoveryAt(root);
                            Toast(restored ? Tx("File restored to its original location.", "Fail dipulihkan ke lokasi asal.") :
                                Tx("File not restored. Recovery record retained; refresh before retrying.", "Fail tidak dipulihkan. Rekod pemulihan dikekalkan; muat semula sebelum mencuba lagi."),
                                restored ? "E73E" : "E7BA");
                        }, err =>
                        {
                            dg = null;
                            int currentGen;
                            if (currentPage == "PageDupes" && modGen.TryGetValue("Dupes", out currentGen) && currentGen == viewGen)
                                ModDupesRecoveryAt(root);
                            Toast(Tx("Restore did not finish. Check the original location and Recovery before retrying.",
                                "Pemulihan tidak selesai. Semak lokasi asal dan Pemulihan sebelum mencuba lagi."), "E916");
                        });
                    });
            });
            restore.IsEnabled = false;
            ModBegin("Dupes", Tx("Duplicate recovery: quarantined files remain on disk. Select a verified recoverable file to restore it without overwriting existing files.", "Pemulihan pendua: fail kuarantin kekal pada cakera. Pilih fail yang disahkan boleh dipulihkan tanpa menulis ganti fail sedia ada."),
                Btn(Tx("Back to duplicates", "Kembali ke pendua"), false, () => ModDupesAt(root)),
                Btn(Tx("Refresh", "Muat semula"), false, () => ModDupesRecoveryAt(root)), restore);
            viewGen = modGen["Dupes"];
            ModBody(Loading(Tx("Checking recovery records...", "Menyemak rekod pemulihan...")));
            FileOps.QuarantineInspection inspection = null;
            ModLoad("Dupes", () => { inspection = FileOps.InspectUserQuarantine(root, () => false, 10000); }, () =>
            {
                if (inspection == null || !inspection.Complete)
                {
                    ModBody(EmptyState("E7BA", Tx("Recovery inventory incomplete", "Inventori pemulihan tidak lengkap"),
                        Tx("Recovery storage could not be fully verified. No restore is available. Files and records are left untouched; refresh to check again.",
                            "Storan pemulihan tidak dapat disahkan sepenuhnya. Pemulihan tidak tersedia. Fail dan rekod tidak disentuh; muat semula untuk menyemak lagi.")));
                    return;
                }
                var noteText = string.Format(Tx("{0} records. {1} unrecognized entries retained. Only verified recoverable files can be restored.",
                    "{0} rekod. {1} entri tidak dikenali dikekalkan. Hanya fail yang disahkan boleh dipulihkan."),
                    inspection.Records.Count, inspection.UnrecognizedEntries);
                if (inspection.Records.Count == 0)
                {
                    ModBody(EmptyState("E777", Tx("No recovery records", "Tiada rekod pemulihan"), noteText));
                    return;
                }
                var rows = inspection.Records.Select(record => new ModRow
                {
                    C0 = record.OriginalPath == null ? record.Id.ToString("N") : Path.GetFileName(record.OriginalPath),
                    C1 = record.OriginalPath == null ? Tx("Unknown", "Tidak diketahui") : Path.GetDirectoryName(record.OriginalPath),
                    C2 = record.OriginalPath == null ? "—" : Fmt.Size(record.Length),
                    C3 = DuplicateRecoveryStatus(record.State), Tag = record
                }).ToList();
                dg = Table(false, Tx("File / record", "Fail / rekod") + "|3", Tx("Original folder", "Folder asal") + "|4", Tx("Size", "Saiz"), Tx("Status", "Status") + "|3");
                dg.SelectionMode = DataGridSelectionMode.Single; dg.IsReadOnly = true; dg.CanUserAddRows = false;
                dg.ItemsSource = rows; dg.SelectedIndex = -1;
                dg.SelectionChanged += (s, e) =>
                {
                    var row = dg.SelectedItem as ModRow;
                    var record = row == null ? null : row.Tag as FileOps.QuarantineRecord;
                    restore.IsEnabled = record != null && record.State == FileOps.QuarantineState.Recoverable;
                };
                var note = Muted(noteText, 12); note.Margin = new Thickness(10, 8, 10, 6);
                ModBody(TableCard(dg, note));
            });
        }

        void ModEmpty()
        {
            ModEmptyAt(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }
        // Explicit root allows the same page to be verified on synthetic fixtures.
        internal void ModEmptyAt(string root)
        {
            FileTable("Empty", Tx("Scan only: find empty folders. Moving folders is paused for safety; system and app folders are skipped.", "Imbas sahaja: cari folder kosong. Pemindahan folder dijeda demi keselamatan; folder sistem dan aplikasi dilangkau."),
                Tx("Looking for empty folders...", "Mencari folder kosong..."),
                new[] { Tx("Folder", "Folder") + "|2", Tx("Location", "Lokasi") + "|5", Tx("Created", "Dicipta") },
                cancel => FileOps.FindEmptyFolderRows(root, cancel), null, null, null);
        }

        void ModDownloads()
        {
            FileTable("Downloads", Tx("Old installers, large downloads and files you have not touched in 90 days. Nothing is ticked for you.", "Pemasang lama, muat turun besar dan fail yang tidak disentuh 90 hari. Tiada apa ditanda secara automatik."),
                Tx("Reading Downloads...", "Membaca Muat Turun..."),
                new[] { Tx("Name", "Nama") + "|4", "!" + Tx("Reason", "Sebab") + "|3", Tx("Size", "Saiz"), Tx("Modified", "Diubah") },
                cancel =>
                {
                    var rows = new List<ModRow>();
                    var exts = new[] { ".exe", ".msi", ".msix", ".zip", ".rar", ".7z", ".iso" };
                    try
                    {
                        foreach (var f in new DirectoryInfo(KnownFolders.Downloads).GetFiles())
                        {
                            if (FileOps.RecoveryPathProtected(f.FullName)) continue;
                            string why = null; long len = f.Length; var age = DateTime.Now - f.LastWriteTime;
                            if (exts.Contains(f.Extension.ToLowerInvariant()) && age.TotalDays > 30) why = Tx("Installer or archive, ", "Pemasang atau arkib, ") + Ago(f.LastWriteTime);
                            else if (len > 500L * 1024 * 1024) why = Tx("Large download", "Muat turun besar");
                            else if (age.TotalDays > 90) why = Tx("Not changed for ", "Tidak diubah selama ") + Ago(f.LastWriteTime);
                            if (why != null) rows.Add(new ModRow { C0 = f.Name, C1 = why, C2 = Fmt.Size(len), C3 = f.LastWriteTime.ToString("d MMM yyyy"), Num = len, Tag = f.FullName });
                        }
                    }
                    catch { }
                    return rows.OrderByDescending(r => r.Num).ToList();
                }, Tx("Move to Recycle Bin", "Pindah ke Tong Kitar"), Tx("Move {0} downloads ({1}) to the Recycle Bin?", "Pindahkan {0} muat turun ({1}) ke Tong Kitar Semula?"),
                sel => sel.Count(r => FileOps.Recycle(new[] { (string)r.Tag })));
        }

        void ModDeepApp()
        {
            FileTable("DeepApp", Tx("Cache folders that apps rebuild by themselves (Cache, Code Cache, GPU cache). Settings, logins and your data are not touched.", "Folder cache yang dibina semula oleh apps (Cache, Code Cache, cache GPU). Tetapan, log masuk dan data anda tidak disentuh."),
                Tx("Measuring app caches...", "Mengukur cache apps..."),
                new[] { Tx("App", "Apps") + "|2", Tx("Cache folder", "Folder cache") + "|5", Tx("Size", "Saiz") },
                cancel => {
                    var scopes = new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) };
                    return FileOps.DiscoverDeepCaches(scopes, cancel).Select(t => {
                        var r = FileOps.CreateCacheRow(t.Item2, scopes);
                        if (r != null) { r.C0 = t.Item1; r.C1 = t.Item2; r.C2 = Fmt.Size(r.Num); }
                        return r;
                    }).Where(r => r != null && r.Num > 1024 * 1024).OrderByDescending(r => r.Num).ToList();
                },
                Tx("Clean selected", "Bersihkan dipilih"), Tx("Empty {0} cache folders ({1})? Close those apps first; files in use are skipped.", "Kosongkan {0} folder cache ({1})? Tutup apps itu dahulu; fail yang digunakan dilangkau."),
                sel => sel.Count(r => FileOps.CleanCacheRow(r, new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) }) > 0));
        }

        void ModResidual()
        {
            FileTable("Residual", Tx("App data folders that do not match any installed program. These may be leftovers of removed apps. Review each one: nothing is ticked, and removal goes to the Recycle Bin.", "Folder data apps yang tidak sepadan dengan program dipasang. Mungkin sisa apps yang dibuang. Semak setiap satu: tiada apa ditanda, dan pembuangan ke Tong Kitar Semula."),
                Tx("Comparing with installed programs...", "Membandingkan dengan program dipasang..."),
                new[] { Tx("Folder", "Folder") + "|2", Tx("Location", "Lokasi") + "|5", Tx("Size", "Saiz"), Tx("Last used", "Terakhir digunakan") },
                cancel =>
                {
                    var known = new List<string>();
                    try { foreach (var a in Programs.List()) { known.Add((a.Name ?? "").ToLowerInvariant()); known.Add((a.Publisher ?? "").ToLowerInvariant()); } } catch { }
                    var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Microsoft", "Packages", "Temp", "Comms", "ConnectedDevicesPlatform", "D3DSCache", "CrashDumps", "Programs", "PlaceholderTileLogoFolder", "Publishers", "Windows", "KEMAS", "Adobe", "Google", "Mozilla", "NVIDIA", "NVIDIA Corporation", "Intel", "AMD", "Package Cache", "VirtualStore", "History", "IsolatedStorage", "SquirrelTemp", "pip", "npm", "npm-cache", "Python", "IconCache.db", "Apple", "Sun", "Oracle", "Lenovo", "Realtek" };
                    var rows = new List<ModRow>();
                    foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) })
                    {
                        string[] dirs; try { dirs = Directory.GetDirectories(root); } catch { continue; }
                        foreach (var d in dirs)
                        {
                            if (cancel()) break;
                            var n = Path.GetFileName(d); if (skip.Contains(n) || n.StartsWith(".")) continue;
                            var key = n.ToLowerInvariant().Replace(" ", "");
                            if (key.Length < 3 || known.Any(k => k.Replace(" ", "").Contains(key) || (key.Length > 4 && key.Contains(k.Replace(" ", "")) && k.Length > 3))) continue;
                            DateTime last; try { last = Directory.GetLastWriteTime(d); } catch { continue; }
                            if ((DateTime.Now - last).TotalDays < 30) continue;   // recently used, probably still in use
                            long sz = FileOps.DirSize(d); if (sz < 512 * 1024) continue;
                            rows.Add(new ModRow { C0 = n, C1 = d, C2 = Fmt.Size(sz), C3 = last.ToString("d MMM yyyy"), Num = sz, Tag = d });
                        }
                    }
                    return rows.OrderByDescending(r => r.Num).ToList();
                }, Tx("Move to Recycle Bin", "Pindah ke Tong Kitar"), Tx("Move {0} folders ({1}) to the Recycle Bin? Only do this if you know the app is gone.", "Pindahkan {0} folder ({1}) ke Tong Kitar Semula? Lakukan hanya jika anda pasti apps itu sudah tiada."),
                sel => sel.Count(r => FileOps.Recycle(new[] { (string)r.Tag })));
        }

        void ModBrowser()
        {
            var la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var browsers = new[] {
                Tuple.Create("Microsoft Edge", Path.Combine(la, @"Microsoft\Edge\User Data")),
                Tuple.Create("Google Chrome", Path.Combine(la, @"Google\Chrome\User Data")),
                Tuple.Create("Brave", Path.Combine(la, @"BraveSoftware\Brave-Browser\User Data")),
                Tuple.Create("Opera", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Opera Software\Opera Stable")),
                Tuple.Create("Firefox", Path.Combine(la, @"Mozilla\Firefox\Profiles")) };
            FileTable("Browser", Tx("Cached web files per browser. History, cookies, passwords and logins are not touched. Close the browser first.", "Fail web cache bagi setiap pelayar. Sejarah, kuki, kata laluan dan log masuk tidak disentuh. Tutup pelayar dahulu."),
                Tx("Measuring browser caches...", "Mengukur cache pelayar..."),
                new[] { Tx("Browser", "Pelayar") + "|2", Tx("Item", "Item") + "|2", Tx("Folder", "Folder") + "|5", Tx("Size", "Saiz") },
                cancel =>
                {
                    var rows = new List<ModRow>();
                    foreach (var b in browsers)
                    {
                        var dirs = FileOps.DiscoverBrowserCaches(b.Item2, new[] { la, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) }, cancel);
                        foreach (var d in dirs.Distinct()) {
                            var r = FileOps.CreateCacheRow(d, new[] { la, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) });
                            if (r != null) { r.C0 = b.Item1; r.C1 = Tx("Cache", "Cache") + " · " + Path.GetFileName(d); r.C2 = d; r.C3 = Fmt.Size(r.Num); rows.Add(r); }
                        }
                    }
                    return rows.OrderByDescending(r => r.Num).ToList();
                }, Tx("Clean selected", "Bersihkan dipilih"), Tx("Empty {0} browser cache folders ({1})? Pages may load a little slower once.", "Kosongkan {0} folder cache pelayar ({1})? Halaman mungkin lambat sedikit sekali."),
                sel => sel.Count(r => FileOps.CleanCacheRow(r, new[] { la, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) }) > 0), true);
        }

        // ============================================================ OVERVIEW
        int CurrentScore() { ComputePenalties(); return (int)Math.Max(5, Math.Min(100, 100 - penDisk - penRam - penJunkStd - penJunkDeep)); }

        void RecordHealthDay()
        {
            try
            {
                var path = Path.Combine(AppInfo.DataDir, "health.json"); var f = new HealthFile();
                if (File.Exists(path)) f = Json.Read<HealthFile>(File.ReadAllText(path)) ?? new HealthFile();
                if (f.Days == null) f.Days = new List<HealthDay>();
                var today = DateTime.Today.ToString("yyyy-MM-dd"); int sc = CurrentScore();
                f.Days.RemoveAll(d => d.Day == today); f.Days.Add(new HealthDay { Day = today, Score = sc });
                f.Days.Sort((a, b) => string.CompareOrdinal(a.Day, b.Day)); if (f.Days.Count > 120) f.Days.RemoveRange(0, f.Days.Count - 120);
                Directory.CreateDirectory(AppInfo.DataDir); File.WriteAllText(path, Json.Write(f));
            }
            catch { }
        }

        void ModHealth()
        {
            ModBegin("Health", Tx("One overview of performance, storage, privacy and security, from real checks on this PC.", "Gambaran prestasi, storan, privasi dan keselamatan daripada semakan sebenar pada PC ini."),
                Btn(Tx("Health timeline", "Garis masa kesihatan"), false, () => E<RadioButton>("NavTimeline").IsChecked = true),
                Btn(Tx("Open Smart Assistant", "Buka Pembantu Pintar"), true, () => E<RadioButton>("NavDoctor").IsChecked = true));
            ModBody(Loading(Tx("Checking...", "Menyemak...")));
            int priv = -1; string av = null; int startN = 0;
            ModLoad("Health", () =>
            {
                priv = PrivacyScore(PrivacyChecks());
                var a = Wmi.Q(@"root\SecurityCenter2", "SELECT displayName FROM AntiVirusProduct"); av = a.Count > 0 ? Wmi.S(a[0], "displayName") : null;
                try { startN = Startup.List().Count(x => x.Enabled); } catch { }
            }, () =>
            {
                int sc = CurrentScore();
                var list = new StackPanel();
                list.Children.Add(CheckRow(Tx("Performance", "Prestasi"), string.Format(Tx("Memory {0}% in use.", "Memori {0}% digunakan."), ramPct), ramPct < 85, Tx("Memory", "Memori"), () => E<RadioButton>("NavRam").IsChecked = true));
                list.Children.Add(CheckRow(Tx("Storage", "Storan"), string.Format(Tx("Drive is {0}% full, {1} of junk found.", "Cakera {0}% penuh, {1} sampah ditemui."), diskPct, Fmt.Size(Math.Max(0, junkTotal))), diskPct < 85 && junkTotal < 1073741824L, Tx("Storage Map", "Peta Storan"), () => E<RadioButton>("NavMap").IsChecked = true));
                list.Children.Add(CheckRow(Tx("Startup", "Permulaan"), string.Format(Tx("{0} apps start with Windows.", "{0} apps bermula dengan Windows."), startN), startN < 6, Tx("Startup", "Permulaan"), () => E<RadioButton>("NavStartup").IsChecked = true));
                list.Children.Add(CheckRow(Tx("Privacy", "Privasi"), string.Format(Tx("Privacy score {0}/100 from your Windows settings.", "Skor privasi {0}/100 daripada tetapan Windows."), priv), priv >= 70, Tx("Privacy Audit", "Audit Privasi"), () => E<RadioButton>("NavPrivacy").IsChecked = true));
                list.Children.Add(CheckRow(Tx("Security", "Keselamatan"), av != null ? Tx("Protection reported by Windows: ", "Perlindungan dilaporkan Windows: ") + av : Tx("No antivirus reported by Windows Security Center.", "Tiada antivirus dilaporkan oleh Windows Security Center."), av != null, Tx("Health Check", "Semakan"), () => E<RadioButton>("NavWinHealth").IsChecked = true));
                var hero = new Grid(); hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) }); hero.ColumnDefinitions.Add(new ColumnDefinition());
                hero.Children.Add(DonutCard(sc, new[] { "#43C6C0", "#3978F6" }, sc.ToString(), Tx("Health score", "Skor kesihatan"), L.T(sc >= 85 ? "pill_great" : sc >= 60 ? "pill_ok" : "pill_bad"), Tx("Based on memory, storage, junk, startup, privacy and protection on this PC.", "Berdasarkan memori, storan, sampah, permulaan, privasi dan perlindungan pada PC ini.")));
                var mini = Stats(2, Stat(Tx("MEMORY", "MEMORI"), ramPct + "%", Tx("in use", "digunakan"), "#8B78F6"), Stat(Tx("DISK", "CAKERA"), diskPct + "%", Tx("full", "penuh"), "#3978F6"), Stat(Tx("PRIVACY", "PRIVASI"), priv + "/100", "", "#43C6C0"), Stat(Tx("STARTUP", "PERMULAAN"), startN.ToString(), Tx("apps", "apps"), "#F4AE43"));
                Grid.SetColumn(mini, 1); hero.Children.Add(mini);
                var top = hero;
                curMod = modPages["Health"]; foreach (var o in curMod.Children.OfType<UIElement>().Where(c => Grid.GetRow(c) == 1).ToList()) curMod.Children.Remove(o);
                ModBody(Rows(top, CardOf(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto })));
            });
        }

        void ModTimeline()
        {
            RecordHealthDay();
            ModBegin("Timeline", Tx("Your PC health score day by day. A point is saved each day you open KEMAS.", "Skor kesihatan PC setiap hari. Satu titik disimpan setiap hari anda buka KEMAS."));
            var f = new HealthFile();
            try { var p = Path.Combine(AppInfo.DataDir, "health.json"); if (File.Exists(p)) f = Json.Read<HealthFile>(File.ReadAllText(p)) ?? f; } catch { }
            var days = f.Days ?? new List<HealthDay>();
            var cv = new Canvas { Height = 180, ClipToBounds = true };
            cv.SizeChanged += (s, e) =>
            {
                cv.Children.Clear(); if (days.Count == 0) return;
                double w = cv.ActualWidth, h = cv.ActualHeight;
                for (int k = 0; k <= 4; k++) { var ln = new System.Windows.Shapes.Line { X1 = 0, X2 = w, Y1 = h - k * h / 4, Y2 = h - k * h / 4, StrokeThickness = 1 }; ln.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "LineBrush"); cv.Children.Add(ln); }
                var pl = new System.Windows.Shapes.Polyline { StrokeThickness = 3, Stroke = Hex("#3978F6"), StrokeLineJoin = PenLineJoin.Round };
                for (int i = 0; i < days.Count; i++) pl.Points.Add(new Point(days.Count == 1 ? w / 2 : 6 + i * (w - 12) / (days.Count - 1), h - days[i].Score / 100.0 * (h - 8) - 4));
                cv.Children.Add(pl);
                foreach (var pt in pl.Points) { var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = Hex("#3978F6") }; Canvas.SetLeft(dot, pt.X - 4); Canvas.SetTop(dot, pt.Y - 4); cv.Children.Add(dot); }
            };
            var dg = Table(false, Tx("Day", "Hari") + "|2", Tx("Score", "Skor") + "|1", "!" + Tx("Status", "Status") + "|2");
            dg.ItemsSource = days.AsEnumerable().Reverse().Select(d => new ModRow { C0 = d.Day, C1 = d.Score + "/100", C2 = L.T(d.Score >= 85 ? "pill_great" : d.Score >= 60 ? "pill_ok" : "pill_bad") }).ToList();
            var chart = CardOf(new StackPanel { Children = { Strong(Tx("Health score", "Skor kesihatan")), cv } }); chart.Margin = new Thickness(0, 0, 0, 14);
            ModBody(Rows(chart, TableCard(dg)));
        }

        // ============================================================ PERFORMANCE
        void ModPerf()
        {
            ModBegin("Perf", Tx("Live CPU, memory, disk and network, plus the apps using the most CPU right now.", "CPU, memori, cakera dan rangkaian secara langsung, serta apps yang paling banyak guna CPU sekarang."));
            var vals = new TextBlock[4]; var subs = new TextBlock[4]; var lines = new System.Windows.Shapes.Polyline[4]; var hist = new List<double>[4];
            var names = new[] { "CPU", Tx("Memory", "Memori"), Tx("Disk", "Cakera"), Tx("Network", "Rangkaian") }; var cols = new[] { "#3978F6", "#8B78F6", "#F4AE43", "#43C6C0" };
            var tiles = new UIElement[4];
            for (int i = 0; i < 4; i++)
            {
                hist[i] = new List<double>();
                var sp = new StackPanel();
                var l = Muted(names[i], 12); l.FontWeight = FontWeights.SemiBold; sp.Children.Add(l);
                vals[i] = new TextBlock { FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Hex(cols[i]), Text = "-" }; sp.Children.Add(vals[i]);
                subs[i] = Muted("", 11.5); sp.Children.Add(subs[i]);
                var c = new Canvas { Width = 200, Height = 40, ClipToBounds = true }; lines[i] = new System.Windows.Shapes.Polyline { Stroke = Hex(cols[i]), StrokeThickness = 2 }; c.Children.Add(lines[i]);
                sp.Children.Add(new Viewbox { Stretch = Stretch.Fill, Height = 40, Margin = new Thickness(0, 8, 0, 0), Child = c });
                var card = CardOf(sp, 18); card.Margin = new Thickness(0, 0, 12, 12); tiles[i] = card;
            }
            var dg = Table(false, Tx("App", "Apps") + "|3", "CPU|1", Tx("Memory", "Memori") + "|1", Tx("Processes", "Proses") + "|1");
            ModBody(Rows(Stats(4, tiles), TableCard(dg)));
            Cpu.Sample();
            long lastNet = NetBytes(); var lastT = DateTime.Now;
            var lastCpu = new Dictionary<int, TimeSpan>();
            PerformanceCounter disk = null; try { disk = new PerformanceCounter("PhysicalDisk", "% Disk Time", "_Total"); disk.NextValue(); } catch { disk = null; }
            Action draw = () =>
            {
                for (int i = 0; i < 4; i++)
                {
                    var h = hist[i]; var pts = new PointCollection(); double mx = i == 3 ? Math.Max(1, h.DefaultIfEmpty(1).Max()) : 100;
                    for (int k = 0; k < h.Count; k++) pts.Add(new Point(k * 200.0 / 29, 40 - Math.Min(1, h[k] / mx) * 36 - 2));
                    lines[i].Points = pts;
                }
            };
            modTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            int tick = 0;
            modTimer.Tick += (s, e) =>
            {
                if (currentPage != "PagePerf") { modTimer.Stop(); return; }
                int cpu = Cpu.Sample(); if (cpu >= 0) { vals[0].Text = cpu + "%"; Push30(hist[0], cpu); }
                subs[0].Text = string.Format(L.T("cores"), Environment.ProcessorCount);
                double total, free; int rp; Memory.Info(out total, out free, out rp); vals[1].Text = rp + "%"; subs[1].Text = Fmt.Size(total - free) + " / " + Fmt.Size(total); Push30(hist[1], rp);
                if (disk != null) { try { var dv = Math.Min(100, disk.NextValue()); vals[2].Text = dv.ToString("0") + "%"; subs[2].Text = Tx("active time", "masa aktif"); Push30(hist[2], dv); } catch { } } else { vals[2].Text = diskPct + "%"; subs[2].Text = Tx("full", "penuh"); }
                long nb = NetBytes(); var now = DateTime.Now; double kbs = (nb - lastNet) / 1024.0 / Math.Max(0.1, (now - lastT).TotalSeconds); lastNet = nb; lastT = now;
                vals[3].Text = kbs >= 1024 ? (kbs / 1024).ToString("0.0") + " MB/s" : kbs.ToString("0") + " KB/s"; subs[3].Text = Tx("send + receive", "hantar + terima"); Push30(hist[3], kbs);
                draw();
                if (tick++ % 2 == 0)
                {
                    var rows = new List<ModRow>(); double secs = 3.0 * Environment.ProcessorCount;
                    var groups = new Dictionary<string, Tuple<double, long, int>>();
                    foreach (var p in Process.GetProcesses())
                    {
                        try
                        {
                            var t = p.TotalProcessorTime; TimeSpan prev; double d = lastCpu.TryGetValue(p.Id, out prev) ? (t - prev).TotalSeconds : 0; lastCpu[p.Id] = t;
                            Tuple<double, long, int> g; groups.TryGetValue(p.ProcessName, out g);
                            groups[p.ProcessName] = Tuple.Create((g == null ? 0 : g.Item1) + d, (g == null ? 0 : g.Item2) + p.WorkingSet64, (g == null ? 0 : g.Item3) + 1);
                        }
                        catch { }
                        finally { p.Dispose(); }
                    }
                    dg.ItemsSource = groups.OrderByDescending(g => g.Value.Item1).Take(25).Select(g => new ModRow { C0 = g.Key, C1 = Math.Min(100, g.Value.Item1 / secs * 100).ToString("0.0") + "%", C2 = Fmt.Size(g.Value.Item2), C3 = g.Value.Item3.ToString() }).ToList();
                }
            };
            modTimer.Start();
        }
        static void Push30(List<double> l, double v) { l.Add(v); if (l.Count > 30) l.RemoveAt(0); }
        static long NetBytes()
        {
            long n = 0;
            try { foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()) if (ni.OperationalStatus == OperationalStatus.Up && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback) { var s = ni.GetIPv4Statistics(); n += s.BytesReceived + s.BytesSent; } } catch { }
            return n;
        }

        void ModBackground()
        {
            ModBegin("Background", Tx("Apps running without a window. Windows system processes are protected and cannot be ended here.", "Apps yang berjalan tanpa tetingkap. Proses sistem Windows dilindungi dan tidak boleh ditamatkan di sini."),
                Btn(Tx("Refresh", "Muat semula"), false, ModBackground));
            ModBody(Loading(Tx("Reading running apps...", "Membaca apps yang berjalan...")));
            List<ModRow> rows = null;
            ModLoad("Background", () =>
            {
                var withWin = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in Process.GetProcesses()) { try { if (p.MainWindowHandle != IntPtr.Zero) withWin.Add(p.ProcessName); } catch { } finally { p.Dispose(); } }
                rows = Memory.Groups().Where(g => !g.Protected && !withWin.Contains(g.App)).Select(g => new ModRow { C0 = g.App, C1 = g.Description, C2 = g.RAM, C3 = g.Procs.ToString(), Num = (long)(g.RamMB * 1048576), Tag = g.App }).ToList();
            }, () =>
            {
                var dg = Table(true, Tx("App", "Apps") + "|2", Tx("Description", "Penerangan") + "|3", Tx("Memory", "Memori") + "|1", Tx("Processes", "Proses") + "|1");
                dg.ItemsSource = rows;
                var end = Btn(Tx("End selected", "Tamatkan dipilih"), false, () =>
                {
                    var sel = rows.Where(r => r.Sel).ToList(); if (sel.Count == 0) { Toast(Tx("Tick the apps first.", "Tandakan apps dahulu."), "E7BA"); return; }
                    Ask(L.T("kill_q"), string.Format(L.T("kill_d"), string.Join(", ", sel.Select(r => r.C0))), L.T("end_apps"), "E7BA", true, () => { foreach (var r in sel) Memory.Kill((string)r.Tag); Delay(600, ModBackground); });
                }, true);
                end.HorizontalAlignment = HorizontalAlignment.Left; end.Margin = new Thickness(8);
                curMod = modPages["Background"]; foreach (var o in curMod.Children.OfType<UIElement>().Where(c => Grid.GetRow(c) == 1).ToList()) curMod.Children.Remove(o);
                ModBody(TableCard(dg, end));
            });
        }

        static List<Tuple<string, string, bool>> PowerPlans()
        {
            var r = new List<Tuple<string, string, bool>>();
            try
            {
                var psi = new ProcessStartInfo("powercfg", "/list") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
                using (var p = Process.Start(psi))
                {
                    var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000);
                    foreach (var line in o.Split('\n'))
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(line, @"([0-9a-fA-F\-]{36})\s+\((.+?)\)(\s*\*)?");
                        if (m.Success) r.Add(Tuple.Create(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Success));
                    }
                }
            }
            catch { }
            return r;
        }
        static bool SetPlan(string guid)
        {
            try { var p = Process.Start(new ProcessStartInfo("powercfg", "/setactive " + guid) { UseShellExecute = false, CreateNoWindow = true }); p.WaitForExit(5000); return p.ExitCode == 0; } catch { return false; }
        }

        void ModProfiles()
        {
            ModBegin("Profiles", Tx("Choose how Windows balances speed and battery. KEMAS switches the Windows power plan; you can switch back any time.", "Pilih cara Windows mengimbangi kelajuan dan bateri. KEMAS menukar pelan kuasa Windows; anda boleh tukar semula bila-bila masa."),
                Btn(Tx("Open power settings", "Buka tetapan kuasa"), false, () => OpenUri("ms-settings:powersleep")));
            ModBody(Loading(Tx("Reading power plans...", "Membaca pelan kuasa...")));
            List<Tuple<string, string, bool>> plans = null;
            ModLoad("Profiles", () => { plans = PowerPlans(); }, () => BuildProfiles(plans));
        }
        void BuildProfiles(List<Tuple<string, string, bool>> plans)
        {
            var desc = new Dictionary<string, string> {
                { "381b4222-f694-41f0-9685-ff5bb260df2e", Tx("Normal performance with sensible power use. Best for most people.", "Prestasi biasa dengan penggunaan kuasa munasabah. Terbaik untuk kebanyakan orang.") },
                { "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Tx("Keeps the CPU at higher speeds. Faster, uses more power and heat.", "Mengekalkan CPU pada kelajuan tinggi. Lebih pantas, guna lebih kuasa dan haba.") },
                { "a1841308-3541-4fab-bc81-f71556f20b4a", Tx("Lower speeds and less background work to stretch battery life.", "Kelajuan rendah dan kurang kerja latar untuk memanjangkan bateri.") },
                { "e9a42b02-d5df-448d-aa00-03f14749eb61", Tx("Maximum performance for demanding work and games.", "Prestasi maksimum untuk kerja berat dan permainan.") } };
            var wrap = new UniformGrid { Columns = Math.Max(1, Math.Min(4, plans.Count)), Margin = new Thickness(0, 0, -12, 0), VerticalAlignment = VerticalAlignment.Top };
            var cols = new[] { "#3978F6", "#8B78F6", "#43C6C0", "#F4AE43", "#ED626B" }; int ci = 0;
            foreach (var p in plans)
            {
                var sp = new StackPanel();
                var tile = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(13), Background = Hex(cols[ci++ % cols.Length]), HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock { Text = Glyph("E945"), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                sp.Children.Add(tile);
                var t = Strong(p.Item2, 15); t.Margin = new Thickness(0, 12, 0, 4); sp.Children.Add(t);
                string d; sp.Children.Add(Muted(desc.TryGetValue(p.Item1.ToLowerInvariant(), out d) ? d : Tx("A custom Windows power plan.", "Pelan kuasa Windows tersuai."), 12));
                var guid = p.Item1;
                var b = p.Item3 ? Btn(Tx("Active", "Aktif"), false, () => { }) : Btn(Tx("Apply", "Guna"), true, () =>
                {
                    Ask(Tx("Switch power plan?", "Tukar pelan kuasa?"), Tx("Windows will use this plan from now on. You can switch back here any time.", "Windows akan guna pelan ini mulai sekarang. Anda boleh tukar semula di sini."), Tx("Apply", "Guna"), "E945", false, () =>
                    {
                        if (SetPlan(guid)) { History.Add("startup", ModTitle("Profiles"), p.Item2); Toast(p.Item2, "E73E"); } else Toast(Tx("Windows did not allow the change.", "Windows tidak membenarkan perubahan."), "E7BA");
                        ModProfiles();
                    });
                });
                b.Margin = new Thickness(0, 14, 0, 0); b.HorizontalAlignment = HorizontalAlignment.Left; sp.Children.Add(b);
                var card = CardOf(sp); card.Margin = new Thickness(0, 0, 12, 12); wrap.Children.Add(card);
            }
            if (plans.Count == 0) ModBody(EmptyState("E945", Tx("No power plans listed", "Tiada pelan kuasa disenaraikan"), Tx("Windows did not list any power plans on this PC.", "Windows tidak menyenaraikan pelan kuasa pada PC ini.")));
            else ModBody(new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }

        void ModBattery()
        {
            ModBegin("Battery", Tx("Battery level, charging and health from Windows. A full report can be created by Windows.", "Paras bateri, pengecasan dan kesihatan daripada Windows. Laporan penuh boleh dicipta oleh Windows."),
                Btn(Tx("Create battery report", "Cipta laporan bateri"), true, () =>
                {
                    var outp = Path.Combine(AppInfo.DataDir, "battery-report.html");
                    Bg("battery report", () => { try { Directory.CreateDirectory(AppInfo.DataDir); var p = Process.Start(new ProcessStartInfo("powercfg", "/batteryreport /output \"" + outp + "\"") { UseShellExecute = false, CreateNoWindow = true }); p.WaitForExit(20000); } catch { } },
                        () => { if (File.Exists(outp)) OpenUri(outp); else Toast(Tx("Windows could not create the report.", "Windows tidak dapat mencipta laporan."), "E7BA"); });
                }));
            var ps = System.Windows.Forms.SystemInformation.PowerStatus;
            if (ps.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery))
            { ModBody(EmptyState("E83F", Tx("No battery found", "Tiada bateri ditemui"), Tx("This PC runs on mains power (a desktop), or Windows did not detect a battery.", "PC ini guna kuasa elektrik terus (desktop), atau Windows tidak mengesan bateri."))); return; }
            ModBody(Loading(Tx("Reading battery...", "Membaca bateri...")));
            long design = 0, full = 0; int cycles = -1;
            ModLoad("Battery", () =>
            {
                foreach (var o in Wmi.Q(@"root\WMI", "SELECT DesignedCapacity FROM BatteryStaticData")) long.TryParse(Wmi.S(o, "DesignedCapacity"), out design);
                foreach (var o in Wmi.Q(@"root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity")) long.TryParse(Wmi.S(o, "FullChargedCapacity"), out full);
                foreach (var o in Wmi.Q(@"root\WMI", "SELECT CycleCount FROM BatteryCycleCount")) int.TryParse(Wmi.S(o, "CycleCount"), out cycles);
            }, () =>
            {
            int pct = (int)Math.Round(ps.BatteryLifePercent * 100);
            string left = ps.BatteryLifeRemaining > 0 ? TimeSpan.FromSeconds(ps.BatteryLifeRemaining).ToString(@"h\:mm") : "-";
            int health = design > 0 && full > 0 ? (int)Math.Round(full * 100.0 / design) : -1;
            var bh = DonutCard(pct, new[] { "#27B77A", "#43C6C0" }, pct + "%", ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? Tx("Charging", "Mengecas") : Tx("On battery", "Guna bateri"), Tx("Battery level", "Paras bateri"), health > 0 ? string.Format(Tx("Battery health {0}% of its original capacity.", "Kesihatan bateri {0}% daripada kapasiti asal."), Math.Min(100, health)) : Tx("Health is not reported by this battery.", "Kesihatan tidak dilaporkan oleh bateri ini."));
            ModBody(Rows(bh, Stats(4,
                Stat(Tx("BATTERY", "BATERI"), pct + "%", ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? Tx("Plugged in", "Dicas") : Tx("On battery", "Guna bateri"), "#27B77A"),
                Stat(Tx("TIME LEFT", "BAKI MASA"), left, Tx("estimated by Windows", "anggaran Windows"), "#3978F6"),
                Stat(Tx("HEALTH", "KESIHATAN"), health > 0 ? Math.Min(100, health) + "%" : "-", health > 0 ? string.Format(Tx("{0} of {1} mWh", "{0} daripada {1} mWh"), full, design) : Tx("not reported", "tidak dilaporkan"), "#8B78F6"),
                Stat(Tx("CYCLES", "KITARAN"), cycles >= 0 ? cycles.ToString() : "-", cycles >= 0 ? Tx("charge cycles", "kitaran cas") : Tx("not reported", "tidak dilaporkan"), "#F4AE43")),
                CardOf(Muted(Tx("Health compares today's full charge with the capacity the battery was designed for. Values come from the battery's own firmware and may not be reported on every laptop.", "Kesihatan membandingkan cas penuh hari ini dengan kapasiti asal bateri. Nilai datang daripada perisian tegar bateri dan mungkin tidak dilaporkan pada setiap komputer riba."), 13))));
            });
        }

        // ============================================================ STORAGE / SECURITY
        void ModDiskHealth()
        {
            ModBegin("DiskHealth", Tx("Drive type, size and the health status Windows reports for each drive.", "Jenis cakera, saiz dan status kesihatan yang dilaporkan Windows bagi setiap cakera."));
            ModBody(Loading(Tx("Reading drives...", "Membaca cakera...")));
            List<ModRow> rows = new List<ModRow>(); bool trim = false;
            ModLoad("DiskHealth", () =>
            {
                foreach (var o in Wmi.Q(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName, MediaType, Size, HealthStatus, BusType, SpindleSpeed FROM MSFT_PhysicalDisk"))
                {
                    string mt = Wmi.S(o, "MediaType"), hs = Wmi.S(o, "HealthStatus"), bt = Wmi.S(o, "BusType"); long sz; long.TryParse(Wmi.S(o, "Size"), out sz);
                    rows.Add(new ModRow { C0 = Wmi.S(o, "FriendlyName"), C1 = mt == "4" ? "SSD" : mt == "3" ? "HDD" : Tx("Unknown", "Tidak diketahui"), C2 = Fmt.Size(sz), C3 = bt == "17" ? "NVMe" : bt == "11" ? "SATA" : bt == "7" ? "USB" : bt, C4 = hs == "0" ? Tx("Healthy", "Sihat") : hs == "1" ? Tx("Warning", "Amaran") : hs == "2" ? Tx("Unhealthy", "Tidak sihat") : Tx("Unknown", "Tidak diketahui") });
                }
                try { var p = Process.Start(new ProcessStartInfo("fsutil", "behavior query DisableDeleteNotify") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }); var o2 = p.StandardOutput.ReadToEnd(); p.WaitForExit(4000); trim = o2.Contains("= 0"); } catch { }
            }, () =>
            {
                var dg = Table(false, Tx("Drive", "Cakera") + "|4", Tx("Type", "Jenis") + "|1", Tx("Size", "Saiz") + "|1", Tx("Bus", "Bas") + "|1", "!" + Tx("Health", "Kesihatan") + "|1"); dg.ItemsSource = rows;
                bool ok = rows.Count > 0 && rows.All(r => r.C4 == Tx("Healthy", "Sihat"));
                var top = Stats(3, Stat(Tx("DRIVES", "CAKERA"), rows.Count.ToString(), "", "#3978F6"), Stat(Tx("STATUS", "STATUS"), rows.Count == 0 ? "-" : ok ? Tx("Good", "Baik") : Tx("Check", "Semak"), Tx("as reported by Windows", "seperti dilaporkan Windows"), ok ? "#27B77A" : "#F4AE43"), Stat("TRIM", trim ? Tx("On", "Hidup") : Tx("Off / unknown", "Mati / tidak diketahui"), Tx("SSD maintenance", "penyelenggaraan SSD"), "#8B78F6"));
                var note = Muted(Tx("Temperature and detailed SMART counters need administrator rights and are not shown.", "Suhu dan kaunter SMART terperinci perlukan hak pentadbir dan tidak ditunjukkan."), 12); note.Margin = new Thickness(10, 8, 10, 6);
                curMod = modPages["DiskHealth"]; foreach (var o in curMod.Children.OfType<UIElement>().Where(c => Grid.GetRow(c) == 1).ToList()) curMod.Children.Remove(o);
                ModBody(Rows(top, TableCard(dg, note)));
            });
        }

        static List<Tuple<string, string, bool, string>> PrivacyChecks()
        {
            Func<RegistryKey, string, string, int> rd = (hive, path, name) => { try { using (var k = hive.OpenSubKey(path)) { var v = k == null ? null : k.GetValue(name); return v == null ? -1 : Convert.ToInt32(v); } } catch { return -1; } };
            Func<string, string> cs = cap => { try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + cap)) return k == null ? "" : (k.GetValue("Value") as string ?? ""); } catch { return ""; } };
            var l = new List<Tuple<string, string, bool, string>>();
            int ad = rd(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");
            l.Add(Tuple.Create(Tx("Advertising ID", "ID Pengiklanan"), ad == 1 ? Tx("On: apps can show personalised ads.", "Hidup: apps boleh tunjuk iklan peribadi.") : Tx("Off.", "Mati."), ad != 1, "ms-settings:privacy-general"));
            int te = rd(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled");
            l.Add(Tuple.Create(Tx("Tailored experiences", "Pengalaman disesuaikan"), te == 1 ? Tx("On: diagnostic data is used for tips and ads.", "Hidup: data diagnostik digunakan untuk tip dan iklan.") : Tx("Off.", "Mati."), te != 1, "ms-settings:privacy-feedback"));
            int sp = rd(Registry.CurrentUser, @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted");
            l.Add(Tuple.Create(Tx("Online speech recognition", "Pengecaman suara dalam talian"), sp == 1 ? Tx("On: voice is sent to Microsoft.", "Hidup: suara dihantar ke Microsoft.") : Tx("Off.", "Mati."), sp != 1, "ms-settings:privacy-speech"));
            int ah = rd(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities");
            l.Add(Tuple.Create(Tx("Activity history", "Sejarah aktiviti"), ah == 0 ? Tx("Off by policy.", "Dimatikan oleh polisi.") : Tx("May be stored on this device.", "Mungkin disimpan pada peranti ini."), ah == 0, "ms-settings:privacy-activityhistory"));
            string loc = cs("location"), cam = cs("webcam"), mic = cs("microphone");
            l.Add(Tuple.Create(Tx("Location", "Lokasi"), loc == "Allow" ? Tx("Apps may use your location.", "Apps boleh guna lokasi anda.") : Tx("Blocked for apps.", "Disekat untuk apps."), loc != "Allow", "ms-settings:privacy-location"));
            l.Add(Tuple.Create(Tx("Camera", "Kamera"), cam == "Allow" ? Tx("Apps may ask to use the camera.", "Apps boleh minta guna kamera.") : Tx("Blocked for apps.", "Disekat untuk apps."), true, "ms-settings:privacy-webcam"));
            l.Add(Tuple.Create(Tx("Microphone", "Mikrofon"), mic == "Allow" ? Tx("Apps may ask to use the microphone.", "Apps boleh minta guna mikrofon.") : Tx("Blocked for apps.", "Disekat untuk apps."), true, "ms-settings:privacy-microphone"));
            int dd = rd(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry");
            l.Add(Tuple.Create(Tx("Diagnostic data", "Data diagnostik"), dd >= 3 ? Tx("Optional data is sent.", "Data pilihan dihantar.") : Tx("Required data only.", "Data wajib sahaja."), dd < 3, "ms-settings:privacy-feedback"));
            return l;
        }
        static int PrivacyScore(List<Tuple<string, string, bool, string>> l) { return l.Count == 0 ? 0 : (int)Math.Round(l.Count(x => x.Item3) * 100.0 / l.Count); }

        void ModPrivacy()
        {
            var l = PrivacyChecks(); int sc = PrivacyScore(l);
            ModBegin("Privacy", Tx("Reads your Windows privacy settings and explains each one. KEMAS changes nothing; each item opens the right Windows setting.", "Membaca tetapan privasi Windows dan menerangkannya. KEMAS tidak mengubah apa-apa; setiap item membuka tetapan Windows yang betul."));
            var list = new StackPanel();
            foreach (var c in l) { var u = c.Item4; list.Children.Add(CheckRow(c.Item1, c.Item2, c.Item3, Tx("Open setting", "Buka tetapan"), () => OpenUri(u))); }
            var ph = new Grid(); ph.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) }); ph.ColumnDefinitions.Add(new ColumnDefinition());
            ph.Children.Add(DonutCard(sc, new[] { "#43C6C0", "#27B77A" }, sc.ToString(), Tx("Privacy score", "Skor privasi"), sc >= 70 ? Tx("Your privacy is well protected", "Privasi anda terlindung baik") : Tx("Some settings share data", "Sesetengah tetapan berkongsi data"), Tx("Each setting below opens the right page in Windows Settings.", "Setiap tetapan di bawah membuka halaman yang betul dalam Tetapan Windows.")));
            var pm = Stats(1, Stat(Tx("PRIVATE", "PERSENDIRIAN"), l.Count(x => x.Item3).ToString(), Tx("settings", "tetapan"), "#3978F6"), Stat(Tx("TO REVIEW", "PERLU DISEMAK"), l.Count(x => !x.Item3).ToString(), Tx("settings", "tetapan"), "#F4AE43"));
            Grid.SetColumn(pm, 1); ph.Children.Add(pm);
            ModBody(Rows(ph,
                CardOf(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto })));
        }

        // Only navigate back to the known Windows Health module after elevation.
        // The actual system repair still requires a separate user action.
        internal void ResumeWinHealthAfterElevation()
        {
            if (!AppInfo.IsStore) Go("NavWinHealth");
        }

        void RequestAdminRestart()
        {
            RequestAdminRestartCore(SaveNow, Cleaner.RelaunchAsAdmin, App.ReleaseMutex,
                () => { QuitRequested = true; W.Close(); });
        }

        void RequestAdminRestartCore(Action save, Func<bool> launch, Action releaseInstance, Action close)
        {
            if (AppInfo.IsStore) { ShowStoreAdminInfo(); return; }
            bool launched = false;
            Action warn = () => Toast(Tx("Administrator restart did not start. KEMAS is still open.",
                "Permintaan pentadbir tidak berjaya. KEMAS kekal terbuka."), "E916");
            // Save on the dispatcher before requesting elevation. While the UAC
            // decision is pending, the shared operation lease stays held.
            RunMaintenanceCore(save, () => { launched = launch(); }, () =>
            {
                if (!launched) { warn(); return; }
                releaseInstance();
            }, err => warn(), () =>
            {
                if (launched) close();
            });
        }

        void ModWinHealth()
        {
            ModBegin("WinHealth", Tx("Windows protection, updates and system file checks. This is not an antivirus.", "Perlindungan Windows, kemas kini dan semakan fail sistem. Ini bukan antivirus."));
            ModBody(Loading(Tx("Checking Windows...", "Menyemak Windows...")));
            List<string> av = new List<string>(); string lastFix = null; bool reboot = false;
            ModLoad("WinHealth", () =>
            {
                foreach (var o in Wmi.Q(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct")) { int st; int.TryParse(Wmi.S(o, "productState"), out st); av.Add(Wmi.S(o, "displayName") + (((st >> 12) & 0xF) == 1 ? "" : " (" + Tx("off", "mati") + ")")); }
                DateTime best = DateTime.MinValue;
                foreach (var o in Wmi.Q(@"root\cimv2", "SELECT InstalledOn FROM Win32_QuickFixEngineering")) { DateTime d; if (DateTime.TryParse(Wmi.S(o, "InstalledOn"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) && d > best) best = d; }
                if (best > DateTime.MinValue) lastFix = best.ToString("d MMM yyyy");
                try { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) reboot = k != null; } catch { }
            }, () =>
            {
                var list = new StackPanel();
                list.Children.Add(CheckRow(Tx("Antivirus", "Antivirus"), av.Count > 0 ? string.Join(", ", av) : Tx("None reported by Windows Security Center.", "Tiada dilaporkan oleh Windows Security Center."), av.Count > 0 && av.Any(a => !a.Contains("(")), Tx("Windows Security", "Windows Security"), () => OpenUri("windowsdefender:")));
                list.Children.Add(CheckRow(Tx("Windows Update", "Windows Update"), (lastFix != null ? Tx("Latest update installed ", "Kemas kini terakhir dipasang ") + lastFix + ". " : "") + (reboot ? Tx("A restart is needed to finish updates.", "Mula semula diperlukan untuk menyiapkan kemas kini.") : Tx("No restart pending.", "Tiada mula semula tertunda.")), !reboot, Tx("Open", "Buka"), () => OpenUri("ms-settings:windowsupdate")));
                Action sfc = () =>
                {
                    if (!IsAdmin()) { Ask(Tx("Administrator needed", "Perlukan pentadbir"), Tx("The system file check (SFC) needs administrator rights. Open KEMAS as administrator, then run it again.", "Semakan fail sistem (SFC) perlukan hak pentadbir. Buka KEMAS sebagai pentadbir, kemudian jalankan semula."), L.T("admin_run_btn"), "E7EF", false, RequestAdminRestart); return; }
                    try { Process.Start(new ProcessStartInfo("cmd.exe", "/k sfc /scannow & echo. & echo DISM check: & DISM /Online /Cleanup-Image /CheckHealth") { UseShellExecute = true }); History.Add("clean", ModTitle("WinHealth"), "SFC + DISM"); } catch { }
                };
                if (AppInfo.IsStore) list.Children.Add(StoreLockCard(Tx("System files (SFC and DISM)", "Fail sistem (SFC dan DISM)")));
                else list.Children.Add(CheckRow(Tx("System files (SFC and DISM)", "Fail sistem (SFC dan DISM)"), Tx("Checks Windows files and repairs them with Windows' own tools. Runs in a separate window and can take 10 to 20 minutes.", "Menyemak fail Windows dan membaikinya dengan alat Windows sendiri. Berjalan dalam tetingkap berasingan, 10 hingga 20 minit."), true, Tx("Run check", "Jalankan semakan"), sfc));
                list.Children.Add(CheckRow(Tx("Reliability history", "Sejarah kebolehpercayaan"), Tx("See recent app crashes and Windows errors.", "Lihat ranap apps dan ralat Windows terkini."), true, Tx("Open", "Buka"), () => { try { Process.Start("perfmon.exe", "/rel"); } catch { } }));
                curMod = modPages["WinHealth"]; foreach (var o in curMod.Children.OfType<UIElement>().Where(c => Grid.GetRow(c) == 1).ToList()) curMod.Children.Remove(o);
                ModBody(CardOf(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }));
            });
        }

        // ============================================================ UTILITIES
        void ModNetwork()
        {
            ModBegin("Network", Tx("Connection, latency, packet loss, DNS and your network adapters.", "Sambungan, kependaman, kehilangan paket, DNS dan penyesuai rangkaian."), Btn(Tx("Test again", "Uji semula"), true, ModNetwork));
            ModBody(Loading(Tx("Testing connection...", "Menguji sambungan...")));
            long avg = -1; int lost = 0, sent = 8; long dns = -1; var rows = new List<ModRow>();
            ModLoad("Network", () =>
            {
                // every probe runs at the same time with a hard limit, so an offline PC answers in about a second, not ten
                var times = new System.Collections.Concurrent.ConcurrentBag<long>();
                var pings = Enumerable.Range(0, sent).Select(i => System.Threading.Tasks.Task.Factory.StartNew(() =>
                {
                    System.Threading.Thread.Sleep(i * 60);
                    try { using (var p = new Ping()) { var r = p.Send("1.1.1.1", 1000); if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime); } } catch { }
                })).ToArray();
                var dnsTask = System.Threading.Tasks.Task.Factory.StartNew(() => { var sw = Stopwatch.StartNew(); Dns.GetHostAddresses("www.microsoft.com"); return sw.ElapsedMilliseconds; });
                try { System.Threading.Tasks.Task.WaitAll(pings, 2500); } catch { }
                lost = sent - times.Count;
                if (times.Count > 0) avg = (long)times.Average();
                try { if (dnsTask.Wait(2000)) dns = dnsTask.Result; } catch { }
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    string ip = ""; try { ip = string.Join(", ", ni.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.Address.ToString())); } catch { }
                    rows.Add(new ModRow { C0 = ni.Name, C1 = ni.NetworkInterfaceType.ToString(), C2 = ni.OperationalStatus == OperationalStatus.Up ? Tx("Connected", "Bersambung") : Tx("Off", "Mati"), C3 = ni.Speed > 0 ? (ni.Speed / 1000000) + " Mbps" : "-", C4 = ip });
                }
            }, () =>
            {
                bool online = avg >= 0;
                var top = Stats(4, Stat(Tx("INTERNET", "INTERNET"), online ? Tx("Online", "Dalam talian") : Tx("Offline", "Luar talian"), "", online ? "#27B77A" : "#ED626B"),
                    Stat(Tx("LATENCY", "KEPENDAMAN"), online ? avg + " ms" : "-", "1.1.1.1", "#3978F6"), Stat(Tx("PACKET LOSS", "KEHILANGAN PAKET"), (lost * 100 / sent) + "%", string.Format(Tx("{0} of {1} lost", "{0} daripada {1} hilang"), lost, sent), lost == 0 ? "#27B77A" : "#F4AE43"),
                    Stat("DNS", dns >= 0 ? dns + " ms" : "-", "www.microsoft.com", "#8B78F6"));
                var dg = Table(false, Tx("Adapter", "Penyesuai") + "|3", Tx("Type", "Jenis") + "|2", "!" + Tx("Status", "Status") + "|1", Tx("Speed", "Kelajuan") + "|1", "IPv4|2"); dg.ItemsSource = rows;
                var note = Muted(string.Format(Tx("Tested at {0}. Press Test again for a fresh result.", "Diuji pada {0}. Tekan Uji semula untuk keputusan baharu."), DateTime.Now.ToString("HH:mm")), 12); note.Margin = new Thickness(10, 8, 10, 6);
                ModBody(Rows(top, TableCard(dg, note)));
            });
        }

        void ModDrivers()
        {
            ModBegin("Drivers", Tx("Installed device drivers with version and date. KEMAS does not install or replace drivers.", "Pemacu peranti yang dipasang dengan versi dan tarikh. KEMAS tidak memasang atau mengganti pemacu."),
                Btn(Tx("Device Manager", "Pengurus Peranti"), false, () => { try { Process.Start("devmgmt.msc"); } catch { } }), Btn(Tx("Check Windows Update", "Semak Windows Update"), true, () => OpenUri("ms-settings:windowsupdate-optionalupdates")));
            ModBody(Loading(Tx("Reading drivers...", "Membaca pemacu...")));
            List<ModRow> rows = new List<ModRow>();
            ModLoad("Drivers", () =>
            {
                foreach (var o in Wmi.Q(@"root\cimv2", "SELECT DeviceName, Manufacturer, DriverVersion, DriverDate, DeviceClass FROM Win32_PnPSignedDriver"))
                {
                    var n = Wmi.S(o, "DeviceName"); if (n.Length == 0) continue;
                    var dd = Wmi.S(o, "DriverDate"); string date = dd.Length >= 8 ? dd.Substring(6, 2) + "/" + dd.Substring(4, 2) + "/" + dd.Substring(0, 4) : "";
                    rows.Add(new ModRow { C0 = n, C1 = Wmi.S(o, "Manufacturer"), C2 = Wmi.S(o, "DeviceClass"), C3 = Wmi.S(o, "DriverVersion"), C4 = date, Num = dd.Length >= 8 ? long.Parse(dd.Substring(0, 8)) : 0 });
                }
            }, () =>
            {
                var dg = Table(false, Tx("Device", "Peranti") + "|4", Tx("Manufacturer", "Pengeluar") + "|2", Tx("Class", "Kelas") + "|1", Tx("Version", "Versi") + "|2", Tx("Date", "Tarikh") + "|1");
                dg.ItemsSource = rows.OrderBy(r => r.C2).ThenBy(r => r.C0).ToList();
                var note = Muted(string.Format(Tx("{0} drivers. Updates come from Windows Update or the device maker.", "{0} pemacu. Kemas kini datang daripada Windows Update atau pengeluar peranti."), rows.Count), 12); note.Margin = new Thickness(10, 8, 10, 6);
                curMod = modPages["Drivers"]; foreach (var o in curMod.Children.OfType<UIElement>().Where(c => Grid.GetRow(c) == 1).ToList()) curMod.Children.Remove(o);
                ModBody(TableCard(dg, note));
            });
        }

        void ModSysInfo()
        {
            ModBegin("SysInfo", Tx("Your PC's hardware and Windows details.", "Butiran perkakasan dan Windows PC anda."), Btn(Tx("Copy all", "Salin semua"), false, () => { try { Clipboard.SetText(sysInfoText ?? ""); Toast(Tx("Copied.", "Disalin."), "E73E"); } catch { } }));
            ModBody(Loading(Tx("Reading hardware...", "Membaca perkakasan...")));
            var rows = new List<ModRow>();
            ModLoad("SysInfo", () =>
            {
                Action<string, string> add = (k, v) => { if (!string.IsNullOrEmpty(v)) rows.Add(new ModRow { C0 = k, C1 = v }); };
                add("Windows", Support.WindowsVersion());
                add(Tx("Computer name", "Nama komputer"), Environment.MachineName);
                try { using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) add("CPU", (k.GetValue("ProcessorNameString") as string ?? "").Trim() + "  ·  " + string.Format(L.T("cores"), Environment.ProcessorCount)); } catch { }
                double total, free; int rp; Memory.Info(out total, out free, out rp); add("RAM", Fmt.Size(total));
                foreach (var o in Wmi.Q(@"root\cimv2", "SELECT Name, AdapterRAM, DriverVersion FROM Win32_VideoController")) add("GPU", Wmi.S(o, "Name") + "  ·  " + Tx("driver ", "pemacu ") + Wmi.S(o, "DriverVersion"));
                try { using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS")) { add(Tx("Motherboard", "Papan induk"), (k.GetValue("BaseBoardManufacturer") + " " + k.GetValue("BaseBoardProduct")).Trim()); add(Tx("Computer model", "Model komputer"), (k.GetValue("SystemManufacturer") + " " + k.GetValue("SystemProductName")).Trim()); add("BIOS", (k.GetValue("BIOSVendor") + " " + k.GetValue("BIOSVersion") + "  ·  " + k.GetValue("BIOSReleaseDate")).Trim()); } } catch { }
                foreach (var d in DriveInfo.GetDrives()) try { if (d.IsReady) add(Tx("Drive ", "Cakera ") + d.Name.TrimEnd('\\'), Fmt.Size(d.TotalSize) + "  ·  " + d.DriveFormat + "  ·  " + Fmt.Size(d.AvailableFreeSpace) + Tx(" free", " kosong")); } catch { }
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()) if (ni.OperationalStatus == OperationalStatus.Up && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback) add(Tx("Network", "Rangkaian"), ni.Description);
                add(Tx("Uptime", "Masa hidup"), TimeSpan.FromMilliseconds(Environment.TickCount & int.MaxValue).ToString(@"d\d\ h\h\ m\m"));
            }, () =>
            {
                sysInfoText = string.Join("\r\n", rows.Select(r => r.C0 + ": " + r.C1));
                var dg = Table(false, Tx("Item", "Item") + "|1", Tx("Details", "Butiran") + "|4"); dg.ItemsSource = rows;
                curMod = modPages["SysInfo"]; foreach (var o in curMod.Children.OfType<UIElement>().Where(c => Grid.GetRow(c) == 1).ToList()) curMod.Children.Remove(o);
                ModBody(TableCard(dg));
            });
        }
        string sysInfoText;

        List<ModRow> shredList = new List<ModRow>();
        void ModShredder()
        {
            DataGrid dg = Table(false, Tx("File", "Fail") + "|3", Tx("Folder", "Folder") + "|4", Tx("Size", "Saiz") + "|1");
            dg.ItemsSource = shredList.ToList();
            ModBegin("Shredder", Tx("Permanently erase files: the content is overwritten before deletion, so it cannot be recovered from the Recycle Bin. On SSDs Windows may still keep old copies internally.", "Padam fail selamanya: kandungan ditulis ganti sebelum dipadam, jadi tidak boleh dipulihkan dari Tong Kitar Semula. Pada SSD, Windows mungkin masih menyimpan salinan lama secara dalaman."),
                Btn(Tx("Add files", "Tambah fail"), false, () =>
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true };
                    if (dlg.ShowDialog() == true)
                    {
                        int skipped = 0;
                        foreach (var f in dlg.FileNames)
                        {
                            if (shredList.Any(r => StringComparer.OrdinalIgnoreCase.Equals((string)r.Tag, f))) continue;
                            FileOps.CacheItem snapshot;
                            if (!FileOps.TryReadDirectItem(f, out snapshot)) { skipped++; continue; }
                            shredList.Add(new ModRow { C0 = Path.GetFileName(snapshot.Path), C1 = Path.GetDirectoryName(snapshot.Path),
                                C2 = Fmt.Size(snapshot.Bytes), Num = snapshot.Bytes, Tag = snapshot.Path, ShredSnapshot = snapshot });
                        }
                        ModShredder();
                        if (skipped > 0) Toast(string.Format(Tx("{0} unavailable or protected files skipped.", "{0} fail tidak tersedia atau dilindungi dilangkau."), skipped), "E7BA");
                    }
                }),
                Btn(Tx("Clear list", "Kosongkan senarai"), false, () => { shredList.Clear(); ModShredder(); }),
                Btn(Tx("Shred permanently", "Musnahkan selamanya"), false, () =>
                {
                    if (shredList.Count == 0) { Toast(Tx("Add files first.", "Tambah fail dahulu."), "E7BA"); return; }
                    var files = shredList.ToList();
                    Ask(Tx("Shred permanently?", "Musnahkan selamanya?"), string.Format(Tx("{0} files ({1}) will be overwritten and deleted. This cannot be undone and they will not go to the Recycle Bin. Protected, changed or unavailable files will be skipped; an interruption may leave a partly overwritten file.", "{0} fail ({1}) akan ditulis ganti dan dipadam. Ini tidak boleh dibatalkan dan tidak masuk Tong Kitar Semula. Fail dilindungi, berubah atau tidak tersedia akan dilangkau; gangguan mungkin meninggalkan fail ditulis ganti sebahagian."), files.Count, Fmt.Size(files.Sum(f => f.Num))), Tx("Shred", "Musnahkan"), "E74D", true, () =>
                    {
                        var completed = new List<ModRow>();
                        RunMaintenance(() => { }, () =>
                        {
                            foreach (var f in files)
                            {
                                if (cancelFlag) break;
                                if (FileOps.ShredFile((string)f.Tag, f.ShredSnapshot)) completed.Add(f);
                            }
                        }, () =>
                        {
                            int ok = completed.Count;
                            if (ok > 0) History.Add("clean", ModTitle("Shredder"), string.Format(Tx("{0} files shredded", "{0} fail dimusnahkan"), ok), string.Join("\n", completed.Select(f => f.C0)));
                            foreach (var f in files) shredList.Remove(f);
                            if (currentPage == "PageShredder") ModShredder();
                            Toast(ok == files.Count ? string.Format(Tx("{0} of {1} shredded.", "{0} daripada {1} dimusnahkan."), ok, files.Count) :
                                string.Format(Tx("{0} of {1} shredded. Other files may be unchanged or partly overwritten; inspect them before retrying.",
                                    "{0} daripada {1} dimusnahkan. Fail lain mungkin tidak berubah atau ditulis ganti sebahagian; semak sebelum mencuba semula."), ok, files.Count), ok == files.Count ? "E73E" : "E7BA");
                        }, err =>
                        {
                            // An interrupted overwrite may already have changed bytes.
                            // Require new explicit snapshots; never retry or report success.
                            foreach (var f in files) shredList.Remove(f);
                            if (currentPage == "PageShredder") ModShredder();
                            Toast(Tx("Shredding did not finish. Files may have been partly overwritten; inspect them before selecting again.",
                                "Pemusnahan tidak selesai. Fail mungkin ditulis ganti sebahagian; semak sebelum memilih semula."), "E916");
                        });
                    });
                }, true));
            var note = Muted(shredList.Count == 0 ? Tx("No files yet. Use \"Add files\".", "Belum ada fail. Guna \"Tambah fail\".") : string.Format(Tx("{0} files, {1}.", "{0} fail, {1}."), shredList.Count, Fmt.Size(shredList.Sum(f => f.Num))), 12); note.Margin = new Thickness(10, 8, 10, 6);
            ModBody(TableCard(dg, note));
        }

        void ModRestore()
        {
            var protection = Btn(Tx("System Protection", "Perlindungan Sistem"), false, () => { try { Process.Start("SystemPropertiesProtection.exe"); } catch { } });
            var create = Btn(Tx("Create restore point", "Cipta titik pemulihan"), true, () =>
                {
                    Ask(Tx("Create a restore point?", "Cipta titik pemulihan?"), Tx("Windows will ask for administrator permission, then save a restore point named \"KEMAS\". It takes about a minute.", "Windows akan meminta kebenaran pentadbir, kemudian menyimpan titik pemulihan bernama \"KEMAS\". Kira-kira seminit."), Tx("Create", "Cipta"), "E777", false, () =>
                    {
                        try
                        {
                            var p = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -WindowStyle Hidden -Command \"Checkpoint-Computer -Description 'KEMAS' -RestorePointType MODIFY_SETTINGS\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
                            History.Add("clean", ModTitle("Restore"), Tx("Restore point requested", "Titik pemulihan diminta"));
                            Toast(Tx("Creating restore point...", "Mencipta titik pemulihan..."), "E777");
                            Delay(60000, () => { if (currentPage == "PageRestore") ModRestore(); });
                        }
                        catch { Toast(Tx("Cancelled.", "Dibatalkan."), "E7BA"); }
                    });
                });
            ModBegin("Restore", Tx("Windows restore points let you roll back system changes. Creating one needs administrator rights.", "Titik pemulihan Windows membolehkan perubahan sistem dibatalkan. Mencipta satu perlukan hak pentadbir."),
                AppInfo.IsStore ? new[] { protection } : new[] { protection, create });
            ModBody(Loading(Tx("Reading restore points...", "Membaca titik pemulihan...")));
            var rows = new List<ModRow>(); bool denied = false;
            ModLoad("Restore", () =>
            {
                var q = Wmi.Q(@"root\default", "SELECT Description, CreationTime, SequenceNumber FROM SystemRestore");
                if (q.Count == 0 && !IsAdmin()) denied = true;
                foreach (var o in q) { var ct = Wmi.S(o, "CreationTime"); string d = ct.Length >= 12 ? ct.Substring(6, 2) + "/" + ct.Substring(4, 2) + "/" + ct.Substring(0, 4) + " " + ct.Substring(8, 2) + ":" + ct.Substring(10, 2) : ct; rows.Add(new ModRow { C0 = Wmi.S(o, "Description"), C1 = d, C2 = "#" + Wmi.S(o, "SequenceNumber") }); }
            }, () =>
            {
                var dg = Table(false, Tx("Description", "Penerangan") + "|4", Tx("Created", "Dicipta") + "|2", Tx("Number", "Nombor") + "|1"); dg.ItemsSource = rows.AsEnumerable().Reverse().ToList();
                var note = Muted(denied ? Tx("Windows only lists restore points to administrators. Open KEMAS as administrator to see them, or use System Protection.", "Windows hanya menyenaraikan titik pemulihan kepada pentadbir. Buka KEMAS sebagai pentadbir, atau guna Perlindungan Sistem.") : rows.Count == 0 ? Tx("No restore points yet. System Protection may be off for drive C:.", "Belum ada titik pemulihan. Perlindungan Sistem mungkin mati untuk cakera C:.") : string.Format(Tx("{0} restore points. Restoring is done from System Protection.", "{0} titik pemulihan. Pemulihan dibuat melalui Perlindungan Sistem."), rows.Count), 12);
                note.Margin = new Thickness(10, 8, 10, 6);
                curMod = modPages["Restore"]; foreach (var o in curMod.Children.OfType<UIElement>().Where(c => Grid.GetRow(c) == 1).ToList()) curMod.Children.Remove(o);
                var table = TableCard(dg, note);
                if (AppInfo.IsStore) ModBody(Rows(StoreLockCard(Tx("Create restore point", "Cipta titik pemulihan")), table));
                else ModBody(table);
            });
        }
    }
}
