using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;

namespace ShoeStore;

internal sealed class Db : IDisposable
{
    const string Library = "winsqlite3";
    const int Row = 100;
    const int Done = 101;
    IntPtr handle;
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_close(IntPtr db);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_exec(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr context, IntPtr error);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int len, out IntPtr stmt, IntPtr tail);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_bind_text(IntPtr stmt, int index, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, int length, IntPtr destructor);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_column_count(IntPtr stmt);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr sqlite3_column_text(IntPtr stmt, int index);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_finalize(IntPtr stmt);

    public Db()
    {
        Check(sqlite3_open(Path.Combine(AppContext.BaseDirectory, "Shop.db"), out handle));
        Check(sqlite3_busy_timeout(handle, 5000));
        Execute("PRAGMA foreign_keys=ON");
        if (Rows("SELECT name FROM sqlite_master WHERE name='product'").Count == 0)
        {
            var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "db", "Shop.sql"));
            Check(sqlite3_exec(handle, script, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
        }
    }

    void Check(int result)
    {
        if (result != 0)
            throw new InvalidOperationException(Marshal.PtrToStringUTF8(sqlite3_errmsg(handle)));
    }

    public List<string[]> Rows(string sql, params object[] values)
    {
        Check(sqlite3_prepare_v2(handle, sql, -1, out var statement, IntPtr.Zero));
        try
        {
            for (int i = 0; i < values.Length; i++)
                Check(sqlite3_bind_text(statement, i + 1, Convert.ToString(values[i], CultureInfo.InvariantCulture)!, -1, new IntPtr(-1)));
            var result = new List<string[]>();
            int status;
            while ((status = sqlite3_step(statement)) == Row)
            {
                var fields = new string[sqlite3_column_count(statement)];
                for (int i = 0; i < fields.Length; i++)
                    fields[i] = Marshal.PtrToStringUTF8(sqlite3_column_text(statement, i)) ?? "";
                result.Add(fields);
            }
            if (status != Done)
                Check(status);
            return result;
        }
        finally
        {
            sqlite3_finalize(statement);
        }
    }

    public void Execute(string sql, params object[] values) => Rows(sql, values);
    public string Scalar(string sql, params object[] values) => Rows(sql, values)[0][0];
    public void InTransaction(Action action)
    {
        Execute("BEGIN IMMEDIATE");
        try
        {
            action();
            Execute("COMMIT");
        }
        catch
        {
            Execute("ROLLBACK");
            throw;
        }
    }
    public void Dispose() => sqlite3_close(handle);
}
