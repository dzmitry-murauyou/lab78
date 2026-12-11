using System.Data;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace Lab78Postgres;

public sealed class MainForm : Form
{
    private readonly TextBox _host = new() { Text = "localhost", Width = 120 };
    private readonly TextBox _port = new() { Text = "5432", Width = 58 };
    private readonly TextBox _database = new() { Width = 130 };
    private readonly TextBox _user = new() { Width = 100 };
    private readonly TextBox _password = new() { Width = 110, UseSystemPasswordChar = true };
    private readonly Button _connectButton = new() { Text = "Подключиться", AutoSize = true };
    private readonly Label _connectionStatus = new() { Text = "Нет подключения", AutoSize = true, ForeColor = Color.DarkRed, Padding = new Padding(8, 7, 0, 0) };
    private readonly ComboBox _structureTable = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly DataGridView _structureGrid = NewGrid();
    private readonly ComboBox _dataTable = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly DataGridView _dataGrid = NewGrid();
    private readonly ComboBox _reportList = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
    private readonly ComboBox _labSchema = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };
    private readonly TextBox _queryText = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 100, Dock = DockStyle.Top, Font = new Font("Consolas", 9) };
    private readonly DataGridView _reportGrid = NewGrid();
    private readonly ComboBox _backupList = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 680 };
    private readonly TextBox _pgDump = new() { Text = "pg_dump", Width = 220 };
    private readonly TextBox _pgRestore = new() { Text = "pg_restore", Width = 220 };
    private DataTable? _dataTableSnapshot;
    private DataTable? _activeReportData;
    private string? _connectionString;
    private readonly string _appFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lab78Postgres");
    private readonly string _favoritesFile;
    private HashSet<string> _favorites = new(StringComparer.Ordinal);
    private List<TableRef> _tables = new();
    private readonly List<ReportSpec> _reports = new();

    public MainForm()
    {
        _favoritesFile = Path.Combine(_appFolder, "saved-reports.json");
        Text = "Лабораторная работа 7–8 — PostgreSQL";
        Width = 1180;
        Height = 780;
        MinimumSize = new Size(900, 620);
        StartPosition = FormStartPosition.CenterScreen;
        BuildReports();
        LoadFavorites();
        BuildLayout();
        _connectButton.Click += (_, _) => Safe(Connect);
        _structureTable.SelectedIndexChanged += (_, _) => Safe(LoadStructure);
        _dataTable.SelectedIndexChanged += (_, _) => Safe(LoadData);
        _reportList.SelectedIndexChanged += (_, _) => ShowReportDefinition();
        _labSchema.SelectedIndexChanged += (_, _) => ShowReportDefinition();
        ShowReportDefinition();
    }

    private static DataGridView NewGrid() => new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false,
        RowHeadersVisible = false
    };

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var connection = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 8, 8, 8), WrapContents = true };
        connection.Controls.AddRange(new Control[] { Field("Сервер", _host), Field("Порт", _port), Field("База", _database), Field("Пользователь", _user), Field("Пароль", _password), _connectButton, _connectionStatus });
        root.Controls.Add(connection, 0, 0);
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildStructureTab());
        tabs.TabPages.Add(BuildDataTab());
        tabs.TabPages.Add(BuildReportsTab());
        tabs.TabPages.Add(BuildBackupTab());
        root.Controls.Add(tabs, 0, 1);
        Controls.Add(root);
        _reportList.DataSource = _reports;
        _reportList.DisplayMember = nameof(ReportSpec.DisplayName);
        if (_reports.Count > 0) _reportList.SelectedIndex = 0;
    }

    private static Control Field(string label, Control input)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(3, 0, 6, 0) };
        panel.Controls.Add(new Label { Text = label, AutoSize = true });
        panel.Controls.Add(input);
        return panel;
    }

    private TabPage BuildStructureTab()
    {
        var page = new TabPage("Таблицы и поля");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Padding = new Padding(8) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        bar.Controls.AddRange(new Control[] { new Label { Text = "Таблица:", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, _structureTable, Button("Обновить", () => RefreshTables()), Button("Создать таблицу", CreateTable), Button("Удалить таблицу (с резервной копией)", DropTable), Button("Добавить поле", AddColumn), Button("Удалить выбранное поле", DropColumn) });
        layout.Controls.Add(bar, 0, 0); layout.Controls.Add(_structureGrid, 0, 1); page.Controls.Add(layout); return page;
    }

    private TabPage BuildDataTab()
    {
        var page = new TabPage("Данные и экспорт");
        _dataGrid.ReadOnly = false;
        _dataGrid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Padding = new Padding(8) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        bar.Controls.AddRange(new Control[] { new Label { Text = "Таблица:", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, _dataTable, Button("Загрузить", LoadData), Button("Добавить строку", AddRow), Button("Сохранить изменения", SaveRows), Button("Удалить выбранную строку (с backup)", DeleteRow), Button("Экспорт CSV / Excel", ExportData) });
        layout.Controls.Add(bar, 0, 0); layout.Controls.Add(_dataGrid, 0, 1); page.Controls.Add(layout); return page;
    }

    private TabPage BuildReportsTab()
    {
        var page = new TabPage("Отчёты (запросы ЛР5–6)");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, Padding = new Padding(8) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        bar.Controls.AddRange(new Control[] { new Label { Text = "Схема ЛР5–6:", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, _labSchema, new Label { Text = "Готовый запрос:", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, _reportList, Button("Выполнить", RunReport), Button("Сохранить / убрать из избранного", ToggleFavorite), Button("Сохранить каталог запросов…", ExportQueryCatalog), Button("Экспорт результата", ExportReport), Button("Обновить список таблиц", RefreshTables) });
        layout.Controls.Add(bar, 0, 0);
        layout.Controls.Add(new Label { Text = "Текст запроса только для просмотра. Ввод SQL в приложении не предусмотрен.", AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(2, 5, 0, 5) }, 0, 1);
        layout.Controls.Add(_queryText, 0, 2); layout.Controls.Add(_reportGrid, 0, 3); page.Controls.Add(layout); return page;
    }

    private TabPage BuildBackupTab()
    {
        var page = new TabPage("Резервное копирование");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(12) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var full = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        full.Controls.AddRange(new Control[] { new Label { Text = "pg_dump:", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, _pgDump, Button("Создать полный backup…", CreateFullBackup), new Label { Text = "pg_restore:", AutoSize = true, Padding = new Padding(8, 7, 0, 0) }, _pgRestore, Button("Восстановить полный backup…", RestoreFullBackup) });
        var archive = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        archive.Controls.AddRange(new Control[] { new Label { Text = "Внутренние backup удалённых таблиц/строк:", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, _backupList, Button("Обновить", LoadBackups), Button("Восстановить выбранный", RestoreSelectedBackup) });
        layout.Controls.Add(full, 0, 0); layout.Controls.Add(archive, 0, 1);
        var note = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopLeft, ForeColor = Color.DimGray, Text = "Полная копия создаётся внешней утилитой pg_dump в custom-format (.dump); для восстановления требуются pg_restore и права владельца БД. Внутренние копии таблиц/строк хранятся в схеме lab78_backups той же базы данных — экспортируйте полный backup отдельно для защиты от потери самого сервера. Перед восстановлением полного backup работа с БД будет изменена.\r\n\r\nПодключение и права пользователя PostgreSQL должны разрешать DDL/DML, чтение таблиц и создание объектов в схеме резервирования." };
        layout.Controls.Add(note, 0, 2); page.Controls.Add(layout); return page;
    }

    private static Button Button(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(4) };
        button.Click += (_, _) => Safe(action); return button;
    }

    private void Safe(Action action)
    {
        try { action(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private NpgsqlConnection OpenConnection()
    {
        if (string.IsNullOrWhiteSpace(_connectionString)) throw new InvalidOperationException("Сначала подключитесь к PostgreSQL.");
        var connection = new NpgsqlConnection(_connectionString); connection.Open(); return connection;
    }

    private void Connect()
    {
        var builder = new NpgsqlConnectionStringBuilder { Host = _host.Text.Trim(), Port = int.Parse(_port.Text), Database = _database.Text.Trim(), Username = _user.Text.Trim(), Password = _password.Text, Timeout = 8, CommandTimeout = 30, SslMode = SslMode.Prefer };
        using var connection = new NpgsqlConnection(builder.ConnectionString); connection.Open();
        _connectionString = builder.ConnectionString;
        _connectionStatus.Text = $"Подключено: {connection.PostgreSqlVersion}"; _connectionStatus.ForeColor = Color.DarkGreen;
        RefreshTables(); LoadBackups();
        MessageBox.Show(this, "Подключение установлено.", "PostgreSQL", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void RefreshTables()
    {
        if (_connectionString is null) return;
        using var conn = OpenConnection();
        using var cmd = new NpgsqlCommand("SELECT table_schema, table_name FROM information_schema.tables WHERE table_type='BASE TABLE' AND table_schema NOT IN ('pg_catalog','information_schema','lab78_backups') AND table_schema NOT LIKE 'pg\\_%' ORDER BY table_schema, table_name", conn);
        using var reader = cmd.ExecuteReader(); _tables = new List<TableRef>();
        while (reader.Read()) _tables.Add(new TableRef(reader.GetString(0), reader.GetString(1)));
        var selectedStructure = _structureTable.SelectedItem as TableRef; var selectedData = _dataTable.SelectedItem as TableRef;
        var selectedSchema = _labSchema.SelectedItem as string;
        _labSchema.DataSource = null;
        var schemas = _tables.Select(t => t.Schema).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList();
        _labSchema.DataSource = schemas;
        if (selectedSchema is not null && schemas.Contains(selectedSchema)) _labSchema.SelectedItem = selectedSchema;
        else if (schemas.Contains("dormitory")) _labSchema.SelectedItem = "dormitory";
        else if (schemas.FirstOrDefault(s => _tables.Any(t => t.Schema == s && t.Name == "students")) is string studentSchema) _labSchema.SelectedItem = studentSchema;
        else if (schemas.Count > 0) _labSchema.SelectedIndex = 0;
        _structureTable.DataSource = null; _dataTable.DataSource = null;
        _structureTable.DataSource = _tables.ToList(); _dataTable.DataSource = _tables.ToList();
        _structureTable.DisplayMember = nameof(TableRef.Display); _dataTable.DisplayMember = nameof(TableRef.Display);
        RestoreSelection(_structureTable, selectedStructure); RestoreSelection(_dataTable, selectedData);
        if (_backupList.Items.Count == 0 && _connectionString is not null) LoadBackups();
    }

    private static void RestoreSelection(ComboBox combo, TableRef? old)
    {
        if (old is null) { if (combo.Items.Count > 0) combo.SelectedIndex = 0; return; }
        for (int i = 0; i < combo.Items.Count; i++) if (combo.Items[i] is TableRef t && t.Schema == old.Schema && t.Name == old.Name) { combo.SelectedIndex = i; return; }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static string Q(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
    private static string QT(TableRef table) => Q(table.Schema) + "." + Q(table.Name);
    private TableRef? SelectedTable(ComboBox combo) => combo.SelectedItem as TableRef;

    private void LoadStructure()
    {
        var table = SelectedTable(_structureTable); if (table is null) return;
        using var conn = OpenConnection();
        using var cmd = new NpgsqlCommand(@"SELECT c.column_name AS ""Поле"", format_type(a.atttypid,a.atttypmod) AS ""Тип"", CASE WHEN c.is_nullable='YES' THEN 'Да' ELSE 'Нет' END AS ""NULL"", c.column_default AS ""По умолчанию"", CASE WHEN pk.column_name IS NULL THEN '' ELSE 'PK' END AS ""Ключ""
FROM information_schema.columns c JOIN pg_namespace n ON n.nspname=c.table_schema JOIN pg_class r ON r.relname=c.table_name AND r.relnamespace=n.oid JOIN pg_attribute a ON a.attrelid=r.oid AND a.attname=c.column_name
LEFT JOIN (SELECT ku.table_schema,ku.table_name,ku.column_name FROM information_schema.table_constraints tc JOIN information_schema.key_column_usage ku ON tc.constraint_name=ku.constraint_name AND tc.table_schema=ku.table_schema AND tc.table_name=ku.table_name WHERE tc.constraint_type='PRIMARY KEY') pk ON pk.table_schema=c.table_schema AND pk.table_name=c.table_name AND pk.column_name=c.column_name
WHERE c.table_schema=@schema AND c.table_name=@table ORDER BY c.ordinal_position", conn);
        cmd.Parameters.AddWithValue("schema", table.Schema); cmd.Parameters.AddWithValue("table", table.Name);
        var dt = ReadTable(cmd); _structureGrid.DataSource = dt;
    }

    private void LoadData()
    {
        var table = SelectedTable(_dataTable); if (table is null) return;
        using var conn = OpenConnection(); using var cmd = new NpgsqlCommand($"SELECT * FROM {QT(table)} LIMIT 1000", conn);
        var dt = ReadTable(cmd); _dataGrid.DataSource = dt; _dataTableSnapshot = dt.Copy();
        var locked = GetPrimaryKeys(conn, table).ToHashSet(StringComparer.Ordinal);
        foreach (var column in GetColumns(conn, table).Where(c => c.Generated || c.IdentityAlways)) locked.Add(column.Name);
        foreach (DataGridViewColumn column in _dataGrid.Columns) column.ReadOnly = locked.Contains(column.Name);
    }

    private static DataTable ReadTable(NpgsqlCommand command)
    {
        using var reader = command.ExecuteReader(); var table = new DataTable(); table.Load(reader); return table;
    }

    private void CreateTable()
    {
        if (_connectionString is null) throw new InvalidOperationException("Сначала подключитесь.");
        string name = Ask("Имя новой таблицы (создаётся в схеме public):", "Новая таблица"); if (string.IsNullOrWhiteSpace(name)) return;
        ValidateIdentifier(name);
        using var conn = OpenConnection(); using var cmd = new NpgsqlCommand($"CREATE TABLE public.{Q(name)} (id integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY)", conn); cmd.ExecuteNonQuery();
        RefreshTables(); MessageBox.Show(this, "Таблица создана с первичным ключом id. Добавьте нужные поля кнопкой «Добавить поле».");
    }

    private void DropTable()
    {
        var table = SelectedTable(_structureTable); if (table is null) return;
        if (MessageBox.Show(this, $"Удалить таблицу {table.Display}? Перед удалением будет сохранена полная копия её структуры и данных.", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        using var conn = OpenConnection(); using var tx = conn.BeginTransaction();
        var backup = CreateSnapshot(conn, tx, table, "table", null, null);
        using var drop = new NpgsqlCommand($"DROP TABLE {QT(table)}", conn, tx); drop.ExecuteNonQuery(); tx.Commit();
        RefreshTables(); LoadBackups(); MessageBox.Show(this, $"Таблица удалена. Backup: {backup}");
    }

    private void AddColumn()
    {
        var table = SelectedTable(_structureTable); if (table is null) return;
        string name = Ask("Имя нового поля:", "new_column"); if (string.IsNullOrWhiteSpace(name)) return; ValidateIdentifier(name);
        string[] types = { "text", "integer", "bigint", "numeric", "boolean", "date", "timestamp without time zone", "uuid" };
        string type = Choose("Тип поля:", types); if (type.Length == 0) return;
        using var conn = OpenConnection(); using var cmd = new NpgsqlCommand($"ALTER TABLE {QT(table)} ADD COLUMN {Q(name)} {type}", conn); cmd.ExecuteNonQuery(); LoadStructure(); LoadData();
    }

    private void DropColumn()
    {
        var table = SelectedTable(_structureTable); if (table is null || _structureGrid.CurrentRow?.Cells[0].Value is not string column) return;
        if (MessageBox.Show(this, $"Удалить поле {column}? Это действие необратимо без резервной копии всей таблицы.", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        using var conn = OpenConnection(); using var tx = conn.BeginTransaction(); CreateSnapshot(conn, tx, table, "table", null, null);
        using var cmd = new NpgsqlCommand($"ALTER TABLE {QT(table)} DROP COLUMN {Q(column)}", conn, tx); cmd.ExecuteNonQuery(); tx.Commit(); LoadStructure(); LoadData(); LoadBackups();
    }

    private List<string> GetPrimaryKeys(NpgsqlConnection conn, TableRef table)
    {
        using var cmd = new NpgsqlCommand(@"SELECT a.attname FROM pg_index i JOIN pg_class t ON t.oid=i.indrelid JOIN pg_namespace n ON n.oid=t.relnamespace JOIN unnest(i.indkey) WITH ORDINALITY k(attnum,ord) ON true JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=k.attnum WHERE i.indisprimary AND n.nspname=@s AND t.relname=@t ORDER BY k.ord", conn);
        cmd.Parameters.AddWithValue("s", table.Schema); cmd.Parameters.AddWithValue("t", table.Name); using var r = cmd.ExecuteReader(); var keys = new List<string>(); while (r.Read()) keys.Add(r.GetString(0)); return keys;
    }

    private void AddRow()
    {
        var table = SelectedTable(_dataTable); if (table is null) return;
        using var conn = OpenConnection(); var cols = GetColumns(conn, table).Where(c => !c.Generated && !c.IdentityAlways).ToList();
        using var form = new RecordDialog(cols, "Добавить строку"); if (form.ShowDialog(this) != DialogResult.OK) return;
        var input = form.Values;
        var insertCols = cols.Where(c => input.TryGetValue(c.Name, out var v) && v is not null).ToList();
        string columnList = string.Join(",", insertCols.Select(c => Q(c.Name)));
        string valueList = string.Join(",", insertCols.Select((c, i) => "CAST(@p" + i + " AS " + c.TypeSql + ")"));
        string sql = insertCols.Count == 0 ? $"INSERT INTO {QT(table)} DEFAULT VALUES" : $"INSERT INTO {QT(table)} ({columnList}) VALUES ({valueList})";
        using var cmd = new NpgsqlCommand(sql, conn); for (int i=0; i<insertCols.Count; i++) cmd.Parameters.AddWithValue($"p{i}", input[insertCols[i].Name]!);
        cmd.ExecuteNonQuery(); LoadData();
    }

    private void SaveRows()
    {
        _dataGrid.EndEdit();
        if (_dataGrid.DataSource is not null) BindingContext[_dataGrid.DataSource].EndCurrentEdit();
        var table = SelectedTable(_dataTable); if (table is null || _dataGrid.DataSource is not DataTable current || _dataTableSnapshot is null) return;
        using var conn = OpenConnection(); var keys = GetPrimaryKeys(conn, table);
        if (keys.Count == 0) throw new InvalidOperationException("Редактирование возможно только для таблиц с первичным ключом.");
        var columns = GetColumns(conn, table).ToDictionary(c => c.Name);
        using var tx = conn.BeginTransaction(); int changed = 0;
        foreach (DataRow row in current.Rows)
        {
            if (row.RowState == DataRowState.Deleted) continue;
            // DataTable из PostgreSQL не гарантирует первичный ключ как DataTable.PrimaryKey — ищем исходную строку по значениям PK.
            var original = FindOriginal(_dataTableSnapshot, row, keys);
            if (original is null) continue;
            var modified = current.Columns.Cast<DataColumn>().Where(c => !keys.Contains(c.ColumnName) && !EqualsDb(row[c], original[c.ColumnName])).ToList();
            if (modified.Count == 0) continue;
            string setSql = string.Join(",", modified.Select((c,i) => $"{Q(c.ColumnName)}=CAST(@v{i} AS {columns[c.ColumnName].TypeSql})"));
            string whereSql = string.Join(" AND ", keys.Select((k,i) => $"{Q(k)} IS NOT DISTINCT FROM @k{i}"));
            using var cmd = new NpgsqlCommand($"UPDATE {QT(table)} SET {setSql} WHERE {whereSql}", conn, tx);
            for (int i=0; i<modified.Count; i++) cmd.Parameters.AddWithValue($"v{i}", DbValue(row[modified[i].ColumnName]));
            for (int i=0; i<keys.Count; i++) cmd.Parameters.AddWithValue($"k{i}", DbValue(original[keys[i]]));
            changed += cmd.ExecuteNonQuery();
        }
        tx.Commit(); LoadData(); MessageBox.Show(this, $"Изменений сохранено: {changed} строк.");
    }

    private static DataRow? FindOriginal(DataTable snapshot, DataRow row, List<string> keys)
    {
        foreach (DataRow old in snapshot.Rows)
        {
            bool same = keys.All(k => EqualsDb(old[k], row[k])); if (same) return old;
        }
        return null;
    }
    private static bool EqualsDb(object? a, object? b) => (a is DBNull ? null : a)?.Equals(b is DBNull ? null : b) ?? b is DBNull;
    private static object DbValue(object? value) => value is null || value is DBNull ? DBNull.Value : value;

    private void DeleteRow()
    {
        var table = SelectedTable(_dataTable); if (table is null || _dataGrid.CurrentRow?.DataBoundItem is not DataRowView view) return;
        using var conn = OpenConnection(); var keys = GetPrimaryKeys(conn, table); if (keys.Count == 0) throw new InvalidOperationException("Удаление строк возможно только для таблиц с первичным ключом.");
        var row = view.Row; using var tx = conn.BeginTransaction(); CreateSnapshot(conn, tx, table, "rows", row, keys);
        string where = string.Join(" AND ", keys.Select((k,i) => $"{Q(k)} IS NOT DISTINCT FROM @k{i}"));
        using var cmd = new NpgsqlCommand($"DELETE FROM {QT(table)} WHERE {where}", conn, tx);
        for (int i=0;i<keys.Count;i++) cmd.Parameters.AddWithValue($"k{i}", DbValue(row[keys[i]]));
        int count = cmd.ExecuteNonQuery(); tx.Commit(); LoadData(); LoadBackups(); MessageBox.Show(this, $"Удалено строк: {count}. Строка сохранена в backup.");
    }

    private List<ColumnInfo> GetColumns(NpgsqlConnection conn, TableRef table)
    {
        using var cmd = new NpgsqlCommand(@"SELECT c.column_name, format_type(a.atttypid,a.atttypmod), c.is_generated<>'NEVER', c.is_identity='YES' FROM information_schema.columns c JOIN pg_namespace n ON n.nspname=c.table_schema JOIN pg_class r ON r.relname=c.table_name AND r.relnamespace=n.oid JOIN pg_attribute a ON a.attrelid=r.oid AND a.attname=c.column_name WHERE c.table_schema=@s AND c.table_name=@t ORDER BY c.ordinal_position", conn);
        cmd.Parameters.AddWithValue("s", table.Schema); cmd.Parameters.AddWithValue("t", table.Name); using var r=cmd.ExecuteReader(); var result=new List<ColumnInfo>(); while(r.Read()) result.Add(new ColumnInfo(r.GetString(0),r.GetString(1),r.GetBoolean(2),r.GetBoolean(3))); return result;
    }

    private string CreateSnapshot(NpgsqlConnection conn, NpgsqlTransaction tx, TableRef table, string kind, DataRow? row, List<string>? keys)
    {
        using (var ensure = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS lab78_backups; CREATE TABLE IF NOT EXISTS lab78_backups._index (backup_id bigserial PRIMARY KEY, backup_kind text NOT NULL, source_schema text NOT NULL, source_table text NOT NULL, backup_table text NOT NULL, created_at timestamptz NOT NULL DEFAULT now())", conn, tx)) ensure.ExecuteNonQuery();
        string archive = "b_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_ffff");
        using (var create = new NpgsqlCommand($"CREATE TABLE lab78_backups.{Q(archive)} (LIKE {QT(table)} INCLUDING ALL)", conn, tx)) create.ExecuteNonQuery();
        string copyColumns = string.Join(",", GetColumns(conn, table).Where(c => !c.Generated).Select(c => Q(c.Name)));
        if (kind == "table")
        {
            using var copy = new NpgsqlCommand($"INSERT INTO lab78_backups.{Q(archive)} ({copyColumns}) OVERRIDING SYSTEM VALUE SELECT {copyColumns} FROM {QT(table)}", conn, tx); copy.ExecuteNonQuery();
        }
        else if (kind == "rows" && row is not null && keys is not null)
        {
            string where=string.Join(" AND ",keys.Select((k,i)=>$"{Q(k)} IS NOT DISTINCT FROM @k{i}"));
            using var copy=new NpgsqlCommand($"INSERT INTO lab78_backups.{Q(archive)} ({copyColumns}) OVERRIDING SYSTEM VALUE SELECT {copyColumns} FROM {QT(table)} WHERE {where}",conn,tx);
            for(int i=0;i<keys.Count;i++) copy.Parameters.AddWithValue($"k{i}",DbValue(row[keys[i]])); copy.ExecuteNonQuery();
        }
        using var index = new NpgsqlCommand("INSERT INTO lab78_backups._index (backup_kind,source_schema,source_table,backup_table) VALUES (@k,@s,@t,@b)",conn,tx);
        index.Parameters.AddWithValue("k",kind); index.Parameters.AddWithValue("s",table.Schema); index.Parameters.AddWithValue("t",table.Name); index.Parameters.AddWithValue("b",archive); index.ExecuteNonQuery(); return archive;
    }

    private void LoadBackups()
    {
        if (_connectionString is null) return;
        using var conn=OpenConnection();
        using(var ensure=new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS lab78_backups; CREATE TABLE IF NOT EXISTS lab78_backups._index (backup_id bigserial PRIMARY KEY, backup_kind text NOT NULL, source_schema text NOT NULL, source_table text NOT NULL, backup_table text NOT NULL, created_at timestamptz NOT NULL DEFAULT now())",conn)) ensure.ExecuteNonQuery();
        using var cmd=new NpgsqlCommand("SELECT backup_id, backup_kind, source_schema, source_table, backup_table, created_at FROM lab78_backups._index ORDER BY backup_id DESC",conn); using var r=cmd.ExecuteReader(); var list=new List<BackupRef>(); while(r.Read()) list.Add(new BackupRef(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetDateTime(5)));
        _backupList.DataSource=null; _backupList.DataSource=list; _backupList.DisplayMember=nameof(BackupRef.Display);
    }

    private void ResetIdentitySequences(NpgsqlConnection conn, NpgsqlTransaction tx, TableRef table)
    {
        foreach (var column in GetColumns(conn, table).Where(c => c.IdentityAlways))
        {
            string sql = $"SELECT setval(pg_get_serial_sequence(format('%I.%I', @schema, @table), @column), COALESCE(MAX({Q(column.Name)}), 1), MAX({Q(column.Name)}) IS NOT NULL) FROM {QT(table)}";
            using var cmd = new NpgsqlCommand(sql, conn, tx);
            cmd.Parameters.AddWithValue("schema", table.Schema); cmd.Parameters.AddWithValue("table", table.Name); cmd.Parameters.AddWithValue("column", column.Name); cmd.ExecuteScalar();
        }
    }

    private void RestoreSelectedBackup()
    {
        if (_backupList.SelectedItem is not BackupRef backup) return;
        if(MessageBox.Show(this,$"Восстановить {backup.Display}? Операция добавит данные или создаст таблицу.","Подтверждение",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes) return;
        using var conn=OpenConnection(); using var tx=conn.BeginTransaction(); var target=new TableRef(backup.Schema,backup.Table); string source=$"lab78_backups.{Q(backup.Archive)}";
        if(backup.Kind=="table")
        {
            using(var exists=new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema=@s AND table_name=@t)",conn,tx)){exists.Parameters.AddWithValue("s",backup.Schema); exists.Parameters.AddWithValue("t",backup.Table); if((bool)exists.ExecuteScalar()!) throw new InvalidOperationException("Таблица с таким именем уже существует. Переименуйте/удалите её перед восстановлением.");}
            var archiveTable = new TableRef("lab78_backups", backup.Archive);
            string copyColumns = string.Join(",", GetColumns(conn, archiveTable).Where(c => !c.Generated).Select(c => Q(c.Name)));
            using var create=new NpgsqlCommand($"CREATE TABLE {QT(target)} (LIKE {source} INCLUDING ALL); INSERT INTO {QT(target)} ({copyColumns}) OVERRIDING SYSTEM VALUE SELECT {copyColumns} FROM {source}",conn,tx); create.ExecuteNonQuery();
            ResetIdentitySequences(conn, tx, target);
        }
        else
        {
            using var exists=new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema=@s AND table_name=@t)",conn,tx); exists.Parameters.AddWithValue("s",backup.Schema); exists.Parameters.AddWithValue("t",backup.Table); if(!(bool)exists.ExecuteScalar()!) throw new InvalidOperationException("Исходной таблицы нет. Сначала восстановите backup типа «таблица».");
            string copyColumns = string.Join(",", GetColumns(conn, target).Where(c => !c.Generated).Select(c => Q(c.Name)));
            using var copy=new NpgsqlCommand($"INSERT INTO {QT(target)} ({copyColumns}) OVERRIDING SYSTEM VALUE SELECT {copyColumns} FROM {source} ON CONFLICT DO NOTHING",conn,tx); copy.ExecuteNonQuery();
            ResetIdentitySequences(conn, tx, target);
        }
        tx.Commit(); RefreshTables(); LoadData(); MessageBox.Show(this,"Восстановление выполнено.");
    }

    private void BuildReports()
    {
        _reports.Add(new ReportSpec("tables", "Список таблиц пользователя", "SELECT table_schema, table_name FROM information_schema.tables WHERE table_type='BASE TABLE' AND table_schema NOT IN ('pg_catalog','information_schema','lab78_backups') ORDER BY table_schema, table_name", false));
        _reports.Add(new ReportSpec("columns", "Поля выбранной таблицы", "", true));
        _reports.Add(new ReportSpec("count", "Количество строк в выбранной таблице", "", true));
        _reports.Add(new ReportSpec("preview", "Первые 100 строк выбранной таблицы", "", true));
        _reports.Add(new ReportSpec("size", "Размеры таблиц базы данных", "SELECT schemaname, relname, pg_size_pretty(pg_total_relation_size(relid)) FROM pg_catalog.pg_statio_user_tables ORDER BY pg_total_relation_size(relid) DESC", false));
        _reports.Add(new ReportSpec("favorites", "Избранные запросы", "Список отмеченных готовых запросов из каталога", false));

        var labQueries = new (string Id, string Name, string Sql)[]
        {
            ("lab5-01", "ЛР5.01 — Студенты: ФИО и номер билета", @"SELECT fio, student_book
FROM dormitory.students
ORDER BY fio ASC;"),
            ("lab5-02", "ЛР5.02 — Студенты, родившиеся после 01.01.2003", @"SELECT fio, birth_date, phone_number
FROM dormitory.students
WHERE birth_date > '2003-01-01'
ORDER BY birth_date ASC;"),
            ("lab5-03", "ЛР5.03 — Комнаты на 2-м и 3-м этажах, вместимость > 1", @"SELECT room_number, floor, living_capacity
FROM dormitory.housing
WHERE floor IN (2, 3) AND living_capacity > 1
ORDER BY floor ASC;"),
            ("lab5-04", "ЛР5.04 — Неактивные договоры", @"SELECT contract_number, status, check_in_date
FROM dormitory.contract
WHERE NOT status = 'Активен'
ORDER BY contract_number ASC;"),
            ("lab5-05", "ЛР5.05 — ФИО в верхнем регистре и длина", @"SELECT id,
       UPPER(fio) AS fio_upper,
       LENGTH(fio) AS name_length
FROM dormitory.students
ORDER BY name_length DESC;"),
            ("lab5-06", "ЛР5.06 — Платежи и округлённая сумма", @"SELECT id, amount, ROUND(amount, 0) AS rounded_amount, payment_date
FROM dormitory.payment
ORDER BY amount DESC;"),
            ("lab5-07", "ЛР5.07 — Студенты, чьё ФИО заканчивается на «ич»", @"SELECT fio, student_book
FROM dormitory.students
WHERE fio LIKE '%ич'
ORDER BY fio ASC;"),
            ("lab5-08", "ЛР5.08 — Студенты, комнаты и договоры (INNER JOIN)", @"SELECT s.fio, h.room_number, c.contract_number
FROM dormitory.students s
INNER JOIN dormitory.contract c ON s.id = c.student_id
INNER JOIN dormitory.housing h ON c.housing_id = h.id
ORDER BY s.fio ASC;"),
            ("lab5-09", "ЛР5.09 — Новые заявки с ФИО и типом заявки", @"SELECT r.description, r.status, s.fio, rt.name AS request_type
FROM dormitory.request r
INNER JOIN dormitory.students s ON r.student_id = s.id
INNER JOIN dormitory.request_type rt ON r.request_type_id = rt.id
WHERE r.status = 'Новая';"),
            ("lab5-10", "ЛР5.10 — Все студенты и дежурства (LEFT JOIN)", @"SELECT s.fio, d.duty_date, d.shift
FROM dormitory.students s
LEFT JOIN dormitory.duty d ON s.id = d.student_id
ORDER BY s.fio ASC, d.duty_date ASC;"),
            ("lab5-11", "ЛР5.11 — Все типы заявок и их заявки (RIGHT JOIN)", @"SELECT rt.name AS request_type, r.description, r.status
FROM dormitory.request r
RIGHT JOIN dormitory.request_type rt ON r.request_type_id = rt.id
ORDER BY rt.name ASC;"),
            ("lab5-12", "ЛР5.12 — Работы по ОПТ и студенты", @"SELECT o.work_name, o.hours_count, s.fio
FROM dormitory.opp_work o
INNER JOIN dormitory.student_opp so ON o.id = so.opp_id
INNER JOIN dormitory.students s ON so.student_id = s.id
ORDER BY o.work_name ASC, s.fio ASC;"),
            ("lab6-01", "ЛР6.01 — Сводная статистика платежей", @"SELECT COUNT(*) AS total_payments,
       SUM(amount) AS total_amount,
       ROUND(AVG(amount), 2) AS avg_amount,
       MIN(amount) AS min_amount,
       MAX(amount) AS max_amount
FROM dormitory.payment;"),
            ("lab6-02", "ЛР6.02 — Количество комнат и вместимость по этажам", @"SELECT floor,
       COUNT(*) AS rooms_count,
       SUM(living_capacity) AS total_capacity
FROM dormitory.housing
GROUP BY floor
ORDER BY floor ASC;"),
            ("lab6-03", "ЛР6.03 — Часы ОПТ по студентам (более 5 часов)", @"SELECT s.fio,
       COUNT(o.id) AS works_count,
       SUM(o.hours_count) AS total_hours
FROM dormitory.students s
INNER JOIN dormitory.student_opp so ON s.id = so.student_id
INNER JOIN dormitory.opp_work o ON so.opp_id = o.id
GROUP BY s.id, s.fio
HAVING SUM(o.hours_count) > 5
ORDER BY total_hours DESC;"),
            ("lab6-04", "ЛР6.04 — Заявки по типам (не новые, более одной)", @"SELECT rt.name AS request_type,
       COUNT(r.id) AS requests_count
FROM dormitory.request_type rt
INNER JOIN dormitory.request r ON rt.id = r.request_type_id
WHERE r.status <> 'Новая'
GROUP BY rt.id, rt.name
HAVING COUNT(r.id) > 1
ORDER BY requests_count DESC;"),
            ("lab6-05", "ЛР6.05 — Количество договоров и доля по статусам", @"SELECT status,
       COUNT(*) AS contracts_count,
       (SELECT COUNT(*) FROM dormitory.contract) AS total_contracts,
       ROUND((COUNT(*) * 100.0) / (SELECT COUNT(*) FROM dormitory.contract), 2) AS percentage
FROM dormitory.contract
GROUP BY status
ORDER BY contracts_count DESC;"),
            ("lab6-06", "ЛР6.06 — Платежи выше среднего", @"SELECT p.id,
       c.contract_number,
       p.amount,
       p.payment_date
FROM dormitory.payment p
INNER JOIN dormitory.contract c ON p.contract_id = c.id
WHERE p.amount > (SELECT AVG(amount) FROM dormitory.payment)
ORDER BY p.amount DESC;"),
            ("lab6-07", "ЛР6.07 — Студенты, подававшие заявки высокого приоритета", @"SELECT fio, student_book
FROM dormitory.students
WHERE id IN (
    SELECT r.student_id
    FROM dormitory.request r
    INNER JOIN dormitory.request_type rt ON r.request_type_id = rt.id
    WHERE rt.priority_level = 'Высокий'
)
ORDER BY fio ASC;"),
            ("lab6-08", "ЛР6.08 — Комнаты вместимостью не меньше любой на 1-м этаже", @"SELECT room_number, room_type, floor, living_capacity
FROM dormitory.housing
WHERE living_capacity >= ALL (
    SELECT living_capacity
    FROM dormitory.housing
    WHERE floor = 1
)
ORDER BY room_number ASC;"),
            ("lab6-09", "ЛР6.09 — Студенты с назначенными дежурствами (EXISTS)", @"SELECT s.id, s.fio, s.student_book
FROM dormitory.students s
WHERE EXISTS (
    SELECT 1
    FROM dormitory.duty d
    WHERE d.student_id = s.id
)
ORDER BY s.fio ASC;"),
            ("lab6-10", "ЛР6.10 — Этажи с наибольшим числом комнат", @"SELECT floor, COUNT(*) AS rooms_count
FROM dormitory.housing
GROUP BY floor
HAVING COUNT(*) = (
    SELECT MAX(floor_rooms)
    FROM (
        SELECT COUNT(*) AS floor_rooms
        FROM dormitory.housing
        GROUP BY floor
    ) AS counts_subquery
);"),
            ("lab6-11", "ЛР6.11 — Студенты без работ по ОПТ (EXCEPT)", @"SELECT id, fio
FROM dormitory.students
EXCEPT
SELECT s.id, s.fio
FROM dormitory.students s
INNER JOIN dormitory.student_opp so ON s.id = so.student_id
ORDER BY fio ASC;"),
            ("lab6-12", "ЛР6.12 — Отчёт с CTE по активным договорам и платежам", @"WITH active_students AS (
    SELECT s.fio AS info, c.contract_number AS value
    FROM dormitory.students s
    INNER JOIN dormitory.contract c ON s.id = c.student_id
    WHERE c.status = 'Активен'
),
stats AS (
    SELECT 'ВСЕГО АКТИВНЫХ ДОГОВОРОВ:' AS info, CAST(COUNT(*) AS VARCHAR) AS value
    FROM active_students
    UNION ALL
    SELECT 'СРЕДНЯЯ СУММА ОПЛАЧЕННОГО СЧЕТА:' AS info,
           CAST(ROUND(AVG(amount), 2) AS VARCHAR) AS value
    FROM dormitory.payment
    WHERE status = 'Оплачен'
)
SELECT info, value FROM active_students
UNION ALL
SELECT info, value FROM stats;"),
        };
        foreach (var query in labQueries)
            _reports.Add(new ReportSpec(query.Id, query.Name, query.Sql, false));
    }

    private string ReportSql(ReportSpec report, TableRef? selected)
    {
        if (report.Id == "columns") return "SELECT column_name, data_type, is_nullable, column_default FROM information_schema.columns WHERE table_schema = @schema AND table_name = @table ORDER BY ordinal_position";
        if (report.Id == "count" && selected is not null) return $"SELECT count(*) AS row_count FROM {QT(selected)}";
        if (report.Id == "preview" && selected is not null) return $"SELECT * FROM {QT(selected)} LIMIT 100";
        if (report.Id.StartsWith("lab5-", StringComparison.Ordinal) || report.Id.StartsWith("lab6-", StringComparison.Ordinal))
        {
            string schema = _labSchema.SelectedItem as string ?? "dormitory";
            return report.Sql.Replace("dormitory.", Q(schema) + ".", StringComparison.Ordinal);
        }
        return report.Sql;
    }

    private void ShowReportDefinition()
    {
        if (_reportList.SelectedItem is not ReportSpec report) return;
        var selected=SelectedTable(_dataTable) ?? SelectedTable(_structureTable);
        string sql=ReportSql(report, selected);
        if(report.Id is "columns" or "count" or "preview") sql += selected is null ? "\r\n-- Сначала выберите таблицу на вкладке «Данные»." : $"\r\n-- Таблица: {selected.Display}";
        _queryText.Text=sql;
    }

    private void ExportQueryCatalog()
    {
        using var dialog=new SaveFileDialog { Filter="JSON (*.json)|*.json", FileName="lab78-query-catalog.json" };
        if(dialog.ShowDialog(this)!=DialogResult.OK) return;
        var selected=SelectedTable(_dataTable) ?? SelectedTable(_structureTable);
        var catalog=_reports.Select(r=>new { id=r.Id, name=r.DisplayName, sql=ReportSql(r,selected), favorite=_favorites.Contains(r.Id), selectedTable=selected?.Display }).ToList();
        File.WriteAllText(dialog.FileName,JsonSerializer.Serialize(catalog,new JsonSerializerOptions{WriteIndented=true}));
        MessageBox.Show(this,"Каталог фиксированных запросов сохранён в JSON.");
    }

    private void RunReport()
    {
        if (_reportList.SelectedItem is not ReportSpec report) return;
        using var conn=OpenConnection(); DataTable dt;
        if(report.Id=="tables") { using var cmd=new NpgsqlCommand(report.Sql,conn); dt=ReadTable(cmd); }
        else if(report.Id=="size") { using var cmd=new NpgsqlCommand(report.Sql,conn); dt=ReadTable(cmd); }
        else if(report.Id.StartsWith("lab5-", StringComparison.Ordinal) || report.Id.StartsWith("lab6-", StringComparison.Ordinal)) { using var cmd=new NpgsqlCommand(ReportSql(report, null),conn); dt=ReadTable(cmd); }
        else if(report.Id=="favorites") { dt=new DataTable(); dt.Columns.Add("Избранный запрос"); foreach(var f in _reports.Where(x=>_favorites.Contains(x.Id))) dt.Rows.Add(f.DisplayName); }
        else
        {
            var table=SelectedTable(_dataTable) ?? SelectedTable(_structureTable) ?? throw new InvalidOperationException("Сначала выберите таблицу.");
            if(report.Id=="columns") { using var cmd=new NpgsqlCommand("SELECT column_name, data_type, is_nullable, column_default FROM information_schema.columns WHERE table_schema=@s AND table_name=@t ORDER BY ordinal_position",conn); cmd.Parameters.AddWithValue("s",table.Schema); cmd.Parameters.AddWithValue("t",table.Name); dt=ReadTable(cmd); }
            else if(report.Id=="count") { using var cmd=new NpgsqlCommand($"SELECT count(*) AS row_count FROM {QT(table)}",conn); dt=ReadTable(cmd); }
            else { using var cmd=new NpgsqlCommand($"SELECT * FROM {QT(table)} LIMIT 100",conn); dt=ReadTable(cmd); }
        }
        _activeReportData=dt; _reportGrid.DataSource=dt; ShowReportDefinition();
    }

    private void ToggleFavorite()
    {
        if(_reportList.SelectedItem is not ReportSpec report) return;
        if(!_favorites.Add(report.Id)) _favorites.Remove(report.Id);
        Directory.CreateDirectory(_appFolder); File.WriteAllText(_favoritesFile,JsonSerializer.Serialize(_favorites.OrderBy(x=>x),new JsonSerializerOptions{WriteIndented=true}));
        MessageBox.Show(this,_favorites.Contains(report.Id)?"Запрос сохранён в избранном на этом компьютере.":"Запрос убран из избранного.");
    }
    private void LoadFavorites(){try{if(File.Exists(_favoritesFile))_favorites=JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(_favoritesFile))??new();}catch{_favorites=new();}}

    private void ExportData(){if(_dataGrid.DataSource is not DataTable dt) throw new InvalidOperationException("Сначала загрузите таблицу."); ExportCsv(dt);}
    private void ExportReport(){if(_activeReportData is null) throw new InvalidOperationException("Сначала выполните запрос."); ExportCsv(_activeReportData);}
    private void ExportCsv(DataTable dt)
    {
        using var dialog=new SaveFileDialog{Filter="CSV UTF-8 (*.csv)|*.csv|Excel XML 2003 (*.xml)|*.xml",FileName="export.csv"}; if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        if(Path.GetExtension(dialog.FileName).Equals(".xml",StringComparison.OrdinalIgnoreCase)){dt.WriteXml(dialog.FileName,XmlWriteMode.WriteSchema);return;}
        var sb=new StringBuilder(); sb.AppendLine(string.Join(";",dt.Columns.Cast<DataColumn>().Select(c=>Csv(c.ColumnName))));
        foreach(DataRow row in dt.Rows) sb.AppendLine(string.Join(";",dt.Columns.Cast<DataColumn>().Select(c=>Csv(row[c] is DBNull?"":Convert.ToString(row[c],System.Globalization.CultureInfo.InvariantCulture)??""))));
        File.WriteAllText(dialog.FileName,"\uFEFF"+sb, new UTF8Encoding(true)); MessageBox.Show(this,"Экспорт завершён.");
    }
    private static string Csv(string value)=>"\""+value.Replace("\"","\"\"")+"\"";

    private void CreateFullBackup()
    {
        if(_connectionString is null) throw new InvalidOperationException("Сначала подключитесь.");
        using var dialog=new SaveFileDialog{Filter="PostgreSQL backup (*.dump)|*.dump",FileName=$"{_database.Text}_{DateTime.Now:yyyyMMdd_HHmm}.dump"}; if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        RunPgTool(_pgDump.Text.Trim(), new[]{"--format=custom","--no-owner","--no-privileges","--file",dialog.FileName,"--host",_host.Text.Trim(),"--port",_port.Text.Trim(),"--username",_user.Text.Trim(),"--dbname",_database.Text.Trim()},"Полный backup создан.");
    }
    private void RestoreFullBackup()
    {
        if(_connectionString is null) throw new InvalidOperationException("Сначала подключитесь.");
        using var dialog=new OpenFileDialog{Filter="PostgreSQL backup (*.dump)|*.dump|Все файлы (*.*)|*.*"}; if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        if(MessageBox.Show(this,"Восстановление может перезаписать объекты текущей базы. Продолжить?","Опасная операция",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
        RunPgTool(_pgRestore.Text.Trim(),new[]{"--clean","--if-exists","--no-owner","--no-privileges","--host",_host.Text.Trim(),"--port",_port.Text.Trim(),"--username",_user.Text.Trim(),"--dbname",_database.Text.Trim(),dialog.FileName},"Восстановление завершено."); RefreshTables(); LoadBackups();
    }
    private void RunPgTool(string executable,IEnumerable<string> args,string success)
    {
        var psi=new ProcessStartInfo(executable){UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true,CreateNoWindow=true};
        foreach(var arg in args) psi.ArgumentList.Add(arg);
        psi.Environment["PGPASSWORD"]=_password.Text; psi.Environment["PGCONNECT_TIMEOUT"]="15";
        using var process=Process.Start(psi)??throw new InvalidOperationException("Не удалось запустить утилиту PostgreSQL. Укажите полный путь к pg_dump/pg_restore.");
        string stdout=process.StandardOutput.ReadToEnd(); string stderr=process.StandardError.ReadToEnd(); process.WaitForExit();
        if(process.ExitCode!=0) throw new InvalidOperationException($"Утилита завершилась с кодом {process.ExitCode}.\r\n{stderr}\r\n{stdout}");
        MessageBox.Show(this,success+ (string.IsNullOrWhiteSpace(stderr)?"":"\r\n"+stderr),"Backup",MessageBoxButtons.OK,MessageBoxIcon.Information);
    }

    private static void ValidateIdentifier(string value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>63||value.Contains('\0')) throw new ArgumentException("Имя PostgreSQL должно быть длиной 1–63 символа.");
    }
    private static string Ask(string text,string initial)
    {
        using var form=new Form{Text="Ввод",Width=420,Height=145,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false};
        var label=new Label{Text=text,Left=10,Top=10,Width=380}; var input=new TextBox{Text=initial,Left=10,Top=36,Width=380}; var ok=new Button{Text="ОК",DialogResult=DialogResult.OK,Left=230,Top=70,Width=75}; var cancel=new Button{Text="Отмена",DialogResult=DialogResult.Cancel,Left=315,Top=70,Width=75}; form.Controls.AddRange(new Control[]{label,input,ok,cancel}); form.AcceptButton=ok; form.CancelButton=cancel; return form.ShowDialog()==DialogResult.OK?input.Text:"";
    }
    private static string Choose(string text,string[] choices)
    {
        using var form=new Form{Text="Тип данных",Width=360,Height=140,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false}; var label=new Label{Text=text,Left=10,Top=10,Width=320}; var combo=new ComboBox{Left=10,Top=36,Width=320,DropDownStyle=ComboBoxStyle.DropDownList}; combo.Items.AddRange(choices); combo.SelectedIndex=0; var ok=new Button{Text="ОК",DialogResult=DialogResult.OK,Left=175,Top=70,Width=75}; var cancel=new Button{Text="Отмена",DialogResult=DialogResult.Cancel,Left=255,Top=70,Width=75}; form.Controls.AddRange(new Control[]{label,combo,ok,cancel}); form.AcceptButton=ok;form.CancelButton=cancel;return form.ShowDialog()==DialogResult.OK?combo.Text:"";
    }

    private sealed record TableRef(string Schema,string Name){public string Display=>$"{Schema}.{Name}"; public override string ToString()=>Display;}
    private sealed record ColumnInfo(string Name,string TypeSql,bool Generated,bool IdentityAlways);
    private sealed record BackupRef(long Id,string Kind,string Schema,string Table,string Archive,DateTime Created){public string Display=>$"#{Id} | {(Kind=="table"?"таблица":"строка")} | {Schema}.{Table} | {Created.ToLocalTime():g}";}
    private sealed record ReportSpec(string Id,string DisplayName,string Sql,bool NeedsTable){public override string ToString()=>DisplayName;}

    private sealed class RecordDialog:Form
    {
        public Dictionary<string,object?> Values{get;}=new();
        public RecordDialog(List<ColumnInfo> columns,string title)
        {
            Text=title;Width=540;Height=Math.Min(720,150+columns.Count*42);StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.Sizable;MinimizeBox=false;MaximizeBox=false;
            var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};var grid=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Padding=new Padding(10)};grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,35));grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,65));
            foreach(var col in columns){var label=new Label{Text=$"{col.Name} ({col.TypeSql})",AutoSize=true,Anchor=AnchorStyles.Left,Padding=new Padding(0,7,0,0)};var input=new TextBox{Dock=DockStyle.Top,Tag=col};grid.Controls.Add(label);grid.Controls.Add(input);}
            scroll.Controls.Add(grid);var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=45,FlowDirection=FlowDirection.RightToLeft};var ok=new Button{Text="Добавить",DialogResult=DialogResult.OK,AutoSize=true};var cancel=new Button{Text="Отмена",DialogResult=DialogResult.Cancel,AutoSize=true};buttons.Controls.Add(ok);buttons.Controls.Add(cancel);Controls.Add(scroll);Controls.Add(buttons);AcceptButton=ok;CancelButton=cancel;
            ok.Click+=(s,e)=>{Values.Clear();foreach(Control c in grid.Controls)if(c is TextBox box&&box.Tag is ColumnInfo info){if(string.IsNullOrWhiteSpace(box.Text))continue;Values[info.Name]=ParseValue(box.Text,info.TypeSql);} };
        }
        private static object ParseValue(string value,string type)
        {
            string t=type.ToLowerInvariant(); if(t.StartsWith("integer")||t=="int4")return int.Parse(value); if(t.StartsWith("bigint")||t=="int8")return long.Parse(value); if(t.StartsWith("smallint")||t=="int2")return short.Parse(value); if(t.StartsWith("numeric")||t.StartsWith("decimal"))return decimal.Parse(value,System.Globalization.CultureInfo.InvariantCulture); if(t=="boolean"||t=="bool")return bool.Parse(value); if(t=="date")return DateOnly.Parse(value); if(t.StartsWith("timestamp"))return DateTime.Parse(value); if(t=="uuid")return Guid.Parse(value); return value;
        }
    }
}
