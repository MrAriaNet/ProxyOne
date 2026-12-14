using Microsoft.Data.Sqlite;
using ProxyOne.Core.Models;
using System.Text.Json;

namespace ProxyOne.Core.Storage;

public sealed class DataStore
{
    private readonly string _connectionString;
    private readonly object _sync = new();

    public DataStore(string? databasePath = null)
    {
        var path = databasePath ?? AppPaths.DatabasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
        Initialize();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private void Initialize()
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                CREATE TABLE IF NOT EXISTS Accounts (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Enabled INTEGER NOT NULL,
                    UserName TEXT NOT NULL,
                    PasswordProtected TEXT NOT NULL,
                    AuthType INTEGER NOT NULL,
                    IpAddress TEXT NOT NULL,
                    IpRangeStart TEXT NOT NULL,
                    IpRangeEnd TEXT NOT NULL,
                    MacAddress TEXT NOT NULL,
                    IsGroup INTEGER NOT NULL,
                    GroupName TEXT NOT NULL,
                    MaxConnections INTEGER NOT NULL,
                    MaxConcurrentClients INTEGER NOT NULL,
                    BandwidthBytesPerSecond INTEGER NOT NULL,
                    AllowedServices INTEGER NOT NULL,
                    WebFilterName TEXT NOT NULL,
                    TimeScheduleName TEXT NOT NULL,
                    AutoDisableAt TEXT NULL,
                    BytesUploaded INTEGER NOT NULL,
                    BytesDownloaded INTEGER NOT NULL,
                    MaxUploadBytes INTEGER NOT NULL DEFAULT -1,
                    MaxDownloadBytes INTEGER NOT NULL DEFAULT -1
                );
                CREATE TABLE IF NOT EXISTS WebFilters (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL UNIQUE,
                    SiteMode INTEGER NOT NULL,
                    Sites TEXT NOT NULL,
                    ForbiddenUrlExtensions TEXT NOT NULL,
                    ForbiddenContent TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS TimeSchedules (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL UNIQUE,
                    Json TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS UserGroups (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    Description TEXT NOT NULL,
                    Policy INTEGER NOT NULL,
                    AllowedSites TEXT NOT NULL,
                    BlockedSites TEXT NOT NULL,
                    MaxUploadBytes INTEGER NOT NULL DEFAULT -1,
                    MaxDownloadBytes INTEGER NOT NULL DEFAULT -1
                );
                CREATE TABLE IF NOT EXISTS SiteTraffic (
                    UserName TEXT NOT NULL COLLATE NOCASE,
                    Host TEXT NOT NULL,
                    Day TEXT NOT NULL,
                    Connections INTEGER NOT NULL,
                    Blocked INTEGER NOT NULL,
                    BytesUp INTEGER NOT NULL,
                    BytesDown INTEGER NOT NULL,
                    LastSeen TEXT NOT NULL,
                    PRIMARY KEY (UserName, Host, Day)
                );
                CREATE INDEX IF NOT EXISTS IX_SiteTraffic_Day ON SiteTraffic (Day);
                """;
            command.ExecuteNonQuery();
            EnsureColumn(connection, "Accounts", "MaxUploadBytes", "INTEGER NOT NULL DEFAULT -1");
            EnsureColumn(connection, "Accounts", "MaxDownloadBytes", "INTEGER NOT NULL DEFAULT -1");
            EnsureColumn(connection, "UserGroups", "MaxUploadBytes", "INTEGER NOT NULL DEFAULT -1");
            EnsureColumn(connection, "UserGroups", "MaxDownloadBytes", "INTEGER NOT NULL DEFAULT -1");
        }
    }

    private static void EnsureColumn(SqliteConnection connection, string table, string column, string definition)
    {
        using var info = connection.CreateCommand();
        info.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $name;";
        info.Parameters.AddWithValue("$name", column);
        if (Convert.ToInt32(info.ExecuteScalar()) > 0)
        {
            return;
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
    }

    public List<Account> GetAccounts()
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM Accounts ORDER BY UserName COLLATE NOCASE;";
            using var reader = command.ExecuteReader();
            var list = new List<Account>();
            while (reader.Read())
            {
                list.Add(ReadAccount(reader));
            }

            return list;
        }
    }

    public Account? GetAccountById(int id)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM Accounts WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);
            using var reader = command.ExecuteReader();
            return reader.Read() ? ReadAccount(reader) : null;
        }
    }

    public Account? GetAccountByUserName(string userName)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM Accounts WHERE UserName = $user COLLATE NOCASE LIMIT 1;";
            command.Parameters.AddWithValue("$user", userName);
            using var reader = command.ExecuteReader();
            return reader.Read() ? ReadAccount(reader) : null;
        }
    }

    public int SaveAccount(Account account)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            if (account.Id == 0)
            {
                command.CommandText =
                    """
                    INSERT INTO Accounts (
                        Enabled, UserName, PasswordProtected, AuthType, IpAddress, IpRangeStart, IpRangeEnd,
                        MacAddress, IsGroup, GroupName, MaxConnections, MaxConcurrentClients, BandwidthBytesPerSecond,
                        AllowedServices, WebFilterName, TimeScheduleName, AutoDisableAt, BytesUploaded, BytesDownloaded,
                        MaxUploadBytes, MaxDownloadBytes)
                    VALUES (
                        $Enabled, $UserName, $PasswordProtected, $AuthType, $IpAddress, $IpRangeStart, $IpRangeEnd,
                        $MacAddress, $IsGroup, $GroupName, $MaxConnections, $MaxConcurrentClients, $BandwidthBytesPerSecond,
                        $AllowedServices, $WebFilterName, $TimeScheduleName, $AutoDisableAt, $BytesUploaded, $BytesDownloaded,
                        $MaxUploadBytes, $MaxDownloadBytes);
                    SELECT last_insert_rowid();
                    """;
                BindAccount(command, account);
                account.Id = Convert.ToInt32(command.ExecuteScalar());
            }
            else
            {
                command.CommandText =
                    """
                    UPDATE Accounts SET
                        Enabled=$Enabled, UserName=$UserName, PasswordProtected=$PasswordProtected, AuthType=$AuthType,
                        IpAddress=$IpAddress, IpRangeStart=$IpRangeStart, IpRangeEnd=$IpRangeEnd, MacAddress=$MacAddress,
                        IsGroup=$IsGroup, GroupName=$GroupName, MaxConnections=$MaxConnections,
                        MaxConcurrentClients=$MaxConcurrentClients, BandwidthBytesPerSecond=$BandwidthBytesPerSecond,
                        AllowedServices=$AllowedServices, WebFilterName=$WebFilterName, TimeScheduleName=$TimeScheduleName,
                        AutoDisableAt=$AutoDisableAt, MaxUploadBytes=$MaxUploadBytes, MaxDownloadBytes=$MaxDownloadBytes
                    WHERE Id=$Id;
                    """;
                BindAccount(command, account);
                command.Parameters.AddWithValue("$Id", account.Id);
                command.ExecuteNonQuery();
            }

            return account.Id;
        }
    }

    public void DeleteAccount(int id)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Accounts WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }
    }

    public void AddTraffic(int accountId, long uploaded, long downloaded)
    {
        if (accountId <= 0 || (uploaded == 0 && downloaded == 0))
        {
            return;
        }

        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                UPDATE Accounts
                SET BytesUploaded = BytesUploaded + $up, BytesDownloaded = BytesDownloaded + $down
                WHERE Id = $id;
                """;
            command.Parameters.AddWithValue("$up", uploaded);
            command.Parameters.AddWithValue("$down", downloaded);
            command.Parameters.AddWithValue("$id", accountId);
            command.ExecuteNonQuery();
        }
    }

    public List<WebFilterRule> GetWebFilters()
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM WebFilters ORDER BY Name COLLATE NOCASE;";
            using var reader = command.ExecuteReader();
            var list = new List<WebFilterRule>();
            while (reader.Read())
            {
                list.Add(new WebFilterRule
                {
                    Id = reader.GetInt32(0),
                    Name = reader.GetString(1),
                    SiteMode = (SiteFilterMode)reader.GetInt32(2),
                    Sites = reader.GetString(3),
                    ForbiddenUrlExtensions = reader.GetString(4),
                    ForbiddenContent = reader.GetString(5)
                });
            }

            return list;
        }
    }

    public int SaveWebFilter(WebFilterRule rule)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            if (rule.Id == 0)
            {
                command.CommandText =
                    """
                    INSERT INTO WebFilters (Name, SiteMode, Sites, ForbiddenUrlExtensions, ForbiddenContent)
                    VALUES ($Name, $SiteMode, $Sites, $ForbiddenUrlExtensions, $ForbiddenContent);
                    SELECT last_insert_rowid();
                    """;
            }
            else
            {
                command.CommandText =
                    """
                    UPDATE WebFilters SET Name=$Name, SiteMode=$SiteMode, Sites=$Sites,
                        ForbiddenUrlExtensions=$ForbiddenUrlExtensions, ForbiddenContent=$ForbiddenContent
                    WHERE Id=$Id;
                    """;
                command.Parameters.AddWithValue("$Id", rule.Id);
            }

            command.Parameters.AddWithValue("$Name", rule.Name);
            command.Parameters.AddWithValue("$SiteMode", (int)rule.SiteMode);
            command.Parameters.AddWithValue("$Sites", rule.Sites);
            command.Parameters.AddWithValue("$ForbiddenUrlExtensions", rule.ForbiddenUrlExtensions);
            command.Parameters.AddWithValue("$ForbiddenContent", rule.ForbiddenContent);
            if (rule.Id == 0)
            {
                rule.Id = Convert.ToInt32(command.ExecuteScalar());
            }
            else
            {
                command.ExecuteNonQuery();
            }

            return rule.Id;
        }
    }

    public void DeleteWebFilter(int id)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM WebFilters WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }
    }

    public List<TimeScheduleRule> GetTimeSchedules()
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, Name, Json FROM TimeSchedules ORDER BY Name COLLATE NOCASE;";
            using var reader = command.ExecuteReader();
            var list = new List<TimeScheduleRule>();
            while (reader.Read())
            {
                var rule = JsonSerializer.Deserialize<TimeScheduleRule>(reader.GetString(2)) ?? new TimeScheduleRule();
                rule.Id = reader.GetInt32(0);
                rule.Name = reader.GetString(1);
                list.Add(rule);
            }

            return list;
        }
    }

    public int SaveTimeSchedule(TimeScheduleRule rule)
    {
        lock (_sync)
        {
            var json = JsonSerializer.Serialize(rule);
            using var connection = Open();
            using var command = connection.CreateCommand();
            if (rule.Id == 0)
            {
                command.CommandText =
                    """
                    INSERT INTO TimeSchedules (Name, Json) VALUES ($Name, $Json);
                    SELECT last_insert_rowid();
                    """;
                command.Parameters.AddWithValue("$Name", rule.Name);
                command.Parameters.AddWithValue("$Json", json);
                rule.Id = Convert.ToInt32(command.ExecuteScalar());
            }
            else
            {
                command.CommandText = "UPDATE TimeSchedules SET Name=$Name, Json=$Json WHERE Id=$Id;";
                command.Parameters.AddWithValue("$Name", rule.Name);
                command.Parameters.AddWithValue("$Json", json);
                command.Parameters.AddWithValue("$Id", rule.Id);
                command.ExecuteNonQuery();
            }

            return rule.Id;
        }
    }

    public void DeleteTimeSchedule(int id)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM TimeSchedules WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }
    }

    public List<UserGroup> GetUserGroups()
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT Id, Name, Description, Policy, AllowedSites, BlockedSites, MaxUploadBytes, MaxDownloadBytes FROM UserGroups ORDER BY Name COLLATE NOCASE;";
            using var reader = command.ExecuteReader();
            var list = new List<UserGroup>();
            while (reader.Read())
            {
                list.Add(new UserGroup
                {
                    Id = reader.GetInt32(0),
                    Name = reader.GetString(1),
                    Description = reader.GetString(2),
                    Policy = (GroupSitePolicy)reader.GetInt32(3),
                    AllowedSites = reader.GetString(4),
                    BlockedSites = reader.GetString(5),
                    MaxUploadBytes = reader.GetInt64(6),
                    MaxDownloadBytes = reader.GetInt64(7)
                });
            }

            return list;
        }
    }

    /// <summary>Renaming a group moves its member accounts to the new name.</summary>
    public int SaveUserGroup(UserGroup group)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            string? previousName = null;
            if (group.Id != 0)
            {
                using var find = connection.CreateCommand();
                find.CommandText = "SELECT Name FROM UserGroups WHERE Id = $Id;";
                find.Parameters.AddWithValue("$Id", group.Id);
                previousName = find.ExecuteScalar() as string;
            }

            using (var command = connection.CreateCommand())
            {
                command.CommandText = group.Id == 0
                    ? """
                      INSERT INTO UserGroups (Name, Description, Policy, AllowedSites, BlockedSites, MaxUploadBytes, MaxDownloadBytes)
                      VALUES ($Name, $Description, $Policy, $AllowedSites, $BlockedSites, $MaxUploadBytes, $MaxDownloadBytes);
                      SELECT last_insert_rowid();
                      """
                    : """
                      UPDATE UserGroups SET Name=$Name, Description=$Description, Policy=$Policy,
                          AllowedSites=$AllowedSites, BlockedSites=$BlockedSites,
                          MaxUploadBytes=$MaxUploadBytes, MaxDownloadBytes=$MaxDownloadBytes
                      WHERE Id=$Id;
                      """;
                command.Parameters.AddWithValue("$Id", group.Id);
                command.Parameters.AddWithValue("$Name", group.Name);
                command.Parameters.AddWithValue("$Description", group.Description);
                command.Parameters.AddWithValue("$Policy", (int)group.Policy);
                command.Parameters.AddWithValue("$AllowedSites", group.AllowedSites);
                command.Parameters.AddWithValue("$BlockedSites", group.BlockedSites);
                command.Parameters.AddWithValue("$MaxUploadBytes", group.MaxUploadBytes);
                command.Parameters.AddWithValue("$MaxDownloadBytes", group.MaxDownloadBytes);
                if (group.Id == 0)
                {
                    group.Id = Convert.ToInt32(command.ExecuteScalar());
                }
                else
                {
                    command.ExecuteNonQuery();
                }
            }

            if (previousName is not null && !string.Equals(previousName, group.Name, StringComparison.Ordinal))
            {
                using var rename = connection.CreateCommand();
                rename.CommandText = "UPDATE Accounts SET GroupName = $New WHERE GroupName = $Old COLLATE NOCASE;";
                rename.Parameters.AddWithValue("$New", group.Name);
                rename.Parameters.AddWithValue("$Old", previousName);
                rename.ExecuteNonQuery();
            }

            tx.Commit();
            return group.Id;
        }
    }

    /// <summary>Member accounts stay, but lose their group.</summary>
    public void DeleteUserGroup(int id)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            using (var clear = connection.CreateCommand())
            {
                clear.CommandText =
                    "UPDATE Accounts SET GroupName = '' WHERE GroupName = (SELECT Name FROM UserGroups WHERE Id = $id) COLLATE NOCASE;";
                clear.Parameters.AddWithValue("$id", id);
                clear.ExecuteNonQuery();
            }

            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DELETE FROM UserGroups WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", id);
                command.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public void AddSiteTraffic(IEnumerable<SiteTrafficEntry> entries)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            foreach (var entry in entries)
            {
                using var command = connection.CreateCommand();
                command.CommandText =
                    """
                    INSERT INTO SiteTraffic (UserName, Host, Day, Connections, Blocked, BytesUp, BytesDown, LastSeen)
                    VALUES ($UserName, $Host, $Day, $Connections, $Blocked, $BytesUp, $BytesDown, $LastSeen)
                    ON CONFLICT (UserName, Host, Day) DO UPDATE SET
                        Connections = Connections + excluded.Connections,
                        Blocked = Blocked + excluded.Blocked,
                        BytesUp = BytesUp + excluded.BytesUp,
                        BytesDown = BytesDown + excluded.BytesDown,
                        LastSeen = MAX(LastSeen, excluded.LastSeen);
                    """;
                command.Parameters.AddWithValue("$UserName", entry.UserName);
                command.Parameters.AddWithValue("$Host", entry.Host);
                command.Parameters.AddWithValue("$Day", entry.Day.ToString("yyyy-MM-dd"));
                command.Parameters.AddWithValue("$Connections", entry.Connections);
                command.Parameters.AddWithValue("$Blocked", entry.Blocked);
                command.Parameters.AddWithValue("$BytesUp", entry.BytesUp);
                command.Parameters.AddWithValue("$BytesDown", entry.BytesDown);
                command.Parameters.AddWithValue("$LastSeen", entry.LastSeen.ToString("yyyy-MM-dd HH:mm:ss"));
                command.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    /// <summary>Totals per user and host for the inclusive day range; a null user means everyone.</summary>
    public List<SiteTrafficEntry> GetSiteTraffic(string? userName, DateTime fromDay, DateTime toDay)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT UserName, Host, SUM(Connections), SUM(Blocked), SUM(BytesUp), SUM(BytesDown), MAX(LastSeen)
                FROM SiteTraffic
                WHERE Day BETWEEN $From AND $To AND ($User IS NULL OR UserName = $User)
                GROUP BY UserName, Host
                ORDER BY SUM(BytesUp) + SUM(BytesDown) DESC;
                """;
            command.Parameters.AddWithValue("$From", fromDay.ToString("yyyy-MM-dd"));
            command.Parameters.AddWithValue("$To", toDay.ToString("yyyy-MM-dd"));
            command.Parameters.AddWithValue("$User", (object?)userName ?? DBNull.Value);
            using var reader = command.ExecuteReader();
            var list = new List<SiteTrafficEntry>();
            while (reader.Read())
            {
                list.Add(new SiteTrafficEntry
                {
                    UserName = reader.GetString(0),
                    Host = reader.GetString(1),
                    Day = fromDay.Date,
                    Connections = reader.GetInt64(2),
                    Blocked = reader.GetInt64(3),
                    BytesUp = reader.GetInt64(4),
                    BytesDown = reader.GetInt64(5),
                    LastSeen = DateTime.TryParse(reader.GetString(6), out var seen) ? seen : DateTime.MinValue
                });
            }

            return list;
        }
    }

    public List<string> GetSiteTrafficUsers()
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT DISTINCT UserName FROM SiteTraffic ORDER BY UserName COLLATE NOCASE;";
            using var reader = command.ExecuteReader();
            var list = new List<string>();
            while (reader.Read())
            {
                list.Add(reader.GetString(0));
            }

            return list;
        }
    }

    public void DeleteSiteTraffic(string? userName)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM SiteTraffic WHERE ($User IS NULL OR UserName = $User);";
            command.Parameters.AddWithValue("$User", (object?)userName ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
    }

    public void ReplaceAccounts(IEnumerable<Account> accounts)
    {
        lock (_sync)
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            using (var clear = connection.CreateCommand())
            {
                clear.CommandText = "DELETE FROM Accounts;";
                clear.ExecuteNonQuery();
            }

            foreach (var account in accounts)
            {
                account.Id = 0;
                using var command = connection.CreateCommand();
                command.CommandText =
                    """
                    INSERT INTO Accounts (
                        Enabled, UserName, PasswordProtected, AuthType, IpAddress, IpRangeStart, IpRangeEnd,
                        MacAddress, IsGroup, GroupName, MaxConnections, MaxConcurrentClients, BandwidthBytesPerSecond,
                        AllowedServices, WebFilterName, TimeScheduleName, AutoDisableAt, BytesUploaded, BytesDownloaded,
                        MaxUploadBytes, MaxDownloadBytes)
                    VALUES (
                        $Enabled, $UserName, $PasswordProtected, $AuthType, $IpAddress, $IpRangeStart, $IpRangeEnd,
                        $MacAddress, $IsGroup, $GroupName, $MaxConnections, $MaxConcurrentClients, $BandwidthBytesPerSecond,
                        $AllowedServices, $WebFilterName, $TimeScheduleName, $AutoDisableAt, $BytesUploaded, $BytesDownloaded,
                        $MaxUploadBytes, $MaxDownloadBytes);
                    """;
                BindAccount(command, account);
                command.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    private static void BindAccount(SqliteCommand command, Account account)
    {
        command.Parameters.AddWithValue("$Enabled", account.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$UserName", account.UserName);
        command.Parameters.AddWithValue("$PasswordProtected", account.PasswordProtected);
        command.Parameters.AddWithValue("$AuthType", (int)account.AuthType);
        command.Parameters.AddWithValue("$IpAddress", account.IpAddress);
        command.Parameters.AddWithValue("$IpRangeStart", account.IpRangeStart);
        command.Parameters.AddWithValue("$IpRangeEnd", account.IpRangeEnd);
        command.Parameters.AddWithValue("$MacAddress", account.MacAddress);
        command.Parameters.AddWithValue("$IsGroup", account.IsGroup ? 1 : 0);
        command.Parameters.AddWithValue("$GroupName", account.GroupName);
        command.Parameters.AddWithValue("$MaxConnections", account.MaxConnections);
        command.Parameters.AddWithValue("$MaxConcurrentClients", account.MaxConcurrentClients);
        command.Parameters.AddWithValue("$BandwidthBytesPerSecond", account.BandwidthBytesPerSecond);
        command.Parameters.AddWithValue("$AllowedServices", (int)account.AllowedServices);
        command.Parameters.AddWithValue("$WebFilterName", account.WebFilterName);
        command.Parameters.AddWithValue("$TimeScheduleName", account.TimeScheduleName);
        command.Parameters.AddWithValue("$AutoDisableAt",
            account.AutoDisableAt.HasValue ? account.AutoDisableAt.Value.ToString("O") : DBNull.Value);
        command.Parameters.AddWithValue("$BytesUploaded", account.BytesUploaded);
        command.Parameters.AddWithValue("$BytesDownloaded", account.BytesDownloaded);
        command.Parameters.AddWithValue("$MaxUploadBytes", account.MaxUploadBytes);
        command.Parameters.AddWithValue("$MaxDownloadBytes", account.MaxDownloadBytes);
    }

    private static Account ReadAccount(SqliteDataReader reader)
    {
        DateTime? autoDisable = null;
        if (!reader.IsDBNull(17))
        {
            if (DateTime.TryParse(reader.GetString(17), out var parsed))
            {
                autoDisable = parsed;
            }
        }

        return new Account
        {
            Id = reader.GetInt32(0),
            Enabled = reader.GetInt32(1) != 0,
            UserName = reader.GetString(2),
            PasswordProtected = reader.GetString(3),
            AuthType = (AuthType)reader.GetInt32(4),
            IpAddress = reader.GetString(5),
            IpRangeStart = reader.GetString(6),
            IpRangeEnd = reader.GetString(7),
            MacAddress = reader.GetString(8),
            IsGroup = reader.GetInt32(9) != 0,
            GroupName = reader.GetString(10),
            MaxConnections = reader.GetInt32(11),
            MaxConcurrentClients = reader.GetInt32(12),
            BandwidthBytesPerSecond = reader.GetInt64(13),
            AllowedServices = (ProxyServices)reader.GetInt32(14),
            WebFilterName = reader.GetString(15),
            TimeScheduleName = reader.GetString(16),
            AutoDisableAt = autoDisable,
            BytesUploaded = reader.GetInt64(18),
            BytesDownloaded = reader.GetInt64(19),
            MaxUploadBytes = ReadInt64(reader, "MaxUploadBytes", -1),
            MaxDownloadBytes = ReadInt64(reader, "MaxDownloadBytes", -1)
        };
    }

    private static long ReadInt64(SqliteDataReader reader, string name, long fallback)
    {
        for (var i = 0; i < reader.FieldCount; i++)
        {
            if (!string.Equals(reader.GetName(i), name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return reader.IsDBNull(i) ? fallback : reader.GetInt64(i);
        }

        return fallback;
    }
}
