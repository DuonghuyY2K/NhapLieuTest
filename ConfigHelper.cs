using System.Configuration;

public static class ConfigHelper
{
    public static string BackupFolder => ConfigurationManager.AppSettings["BackupFolder"];
    public static string BackupFileName => ConfigurationManager.AppSettings["BackupFileName"];
    public static string BackupFilePath => System.IO.Path.Combine(BackupFolder, BackupFileName);
}