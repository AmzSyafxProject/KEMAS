// One non-blocking, cross-process maintenance lease per Windows user.
// Named mutexes are thread-affine. Acquire and dispose on the same thread.
using System;
using System.Collections.Generic;
using System.Security.Principal;
using System.Threading;

namespace Kemas
{
    internal static class MaintenanceGate
    {
        [ThreadStatic] static HashSet<string> heldHere;

        internal static IDisposable TryAcquire()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    var sid = identity.User;
                    return sid == null ? null : TryAcquire(sid.Value);
                }
            }
            catch { return null; } // unknown identity must never bypass the gate
        }

        internal static IDisposable TryAcquire(string scope)
        {
            if (string.IsNullOrEmpty(scope) || scope.Length > 160) return null;
            foreach (char c in scope)
                if (!(c >= 'A' && c <= 'Z') && !(c >= 'a' && c <= 'z') &&
                    !(c >= '0' && c <= '9') && c != '-') return null;

            // Global is intentional: scheduled tasks can run in a different Windows
            // session than the interactive window. Scope includes the user's SID.
            string name = @"Global\KEMAS_Maintenance_v1_" + scope;
            if (heldHere == null) heldHere = new HashSet<string>(StringComparer.Ordinal);
            if (heldHere.Contains(name)) return null; // Mutex.WaitOne itself is reentrant.

            Mutex gate = null;
            bool owned = false;
            try
            {
                gate = new Mutex(false, name);
                try { owned = gate.WaitOne(0); }
                catch (AbandonedMutexException) { owned = true; } // the former process is gone
                if (!owned) return null;
                heldHere.Add(name);
                var lease = new Lease(gate, name);
                gate = null; // ownership transfers to the lease
                return lease;
            }
            catch
            {
                return null; // access denied, invalid namespace or other OS failure: fail closed
            }
            finally
            {
                if (gate != null)
                {
                    if (owned) { try { gate.ReleaseMutex(); } catch { } heldHere.Remove(name); }
                    gate.Dispose();
                }
            }
        }

        sealed class Lease : IDisposable
        {
            Mutex gate;
            readonly string name;
            readonly int owner = Thread.CurrentThread.ManagedThreadId;
            internal Lease(Mutex value, string key) { gate = value; name = key; }
            public void Dispose()
            {
                if (gate == null) return;
                if (owner != Thread.CurrentThread.ManagedThreadId)
                    throw new InvalidOperationException("Maintenance lease must be released on its owning thread.");
                gate.ReleaseMutex();
                gate.Dispose();
                gate = null;
                heldHere.Remove(name);
            }
        }
    }
}
