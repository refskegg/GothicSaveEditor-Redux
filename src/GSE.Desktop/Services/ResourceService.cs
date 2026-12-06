using System;
using System.Windows;

namespace GSE.Desktop.Services
{
    public static class ResourceServices
    {
        public static string GetString(string resourceName)
        {
            try
            {
                var res = Application.Current?.TryFindResource(resourceName);
                return res?.ToString() ?? resourceName;
            }
            catch
            {
                return "";
            }
        }
    }
}
