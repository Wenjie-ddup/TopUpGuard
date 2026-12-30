using System;
using System.Runtime.InteropServices;
using System.Security.AccessControl;

namespace TopUpGuard
{
    internal static class KernelObjectSecurity
    {
        public const string CrossIntegrityDaclSddl = "D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;0x100002;;;BU)";
        private const string MediumIntegrityLabelSddl = "S:(ML;;NW;;;ME)";
        private const uint SddlRevision = 1;
        private const uint LabelSecurityInformation = 0x00000010;

        public static EventWaitHandleSecurity CreateEventSecurity()
        {
            var security = new EventWaitHandleSecurity();
            security.SetSecurityDescriptorSddlForm(CrossIntegrityDaclSddl);
            return security;
        }

        public static void TryApplyMediumIntegrityLabel(SafeHandle handle)
        {
            if (handle == null || handle.IsInvalid)
            {
                return;
            }

            IntPtr sd = IntPtr.Zero;
            try
            {
                uint size;
                if (ConvertStringSecurityDescriptorToSecurityDescriptor(MediumIntegrityLabelSddl, SddlRevision, out sd, out size) && sd != IntPtr.Zero)
                {
                    SetKernelObjectSecurity(handle.DangerousGetHandle(), LabelSecurityInformation, sd);
                }
            }
            catch
            {
            }
            finally
            {
                if (sd != IntPtr.Zero)
                {
                    LocalFree(sd);
                }
            }
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out IntPtr securityDescriptor, out uint size);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool SetKernelObjectSecurity(IntPtr handle, uint securityInformation, IntPtr securityDescriptor);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);
    }
}
