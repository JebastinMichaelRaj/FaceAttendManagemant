using Microsoft.Data.SqlClient;

namespace FaceAttend.Data;

/// <summary>Null-safe column readers by name.</summary>
public static class ReaderExtensions
{
    public static string S(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? "" : r.GetString(i); }
    public static string? SN(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? null : r.GetString(i); }
    public static int I(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? 0 : Convert.ToInt32(r.GetValue(i)); }
    public static int? IN(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? null : Convert.ToInt32(r.GetValue(i)); }
    public static long L(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? 0 : Convert.ToInt64(r.GetValue(i)); }
    public static bool B(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return !r.IsDBNull(i) && r.GetBoolean(i); }
    public static double? DN(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? null : Convert.ToDouble(r.GetValue(i)); }
    public static decimal? MN(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? null : Convert.ToDecimal(r.GetValue(i)); }
    public static decimal M(this SqlDataReader r, string c) => r.MN(c) ?? 0m;
    public static DateTime DT(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? default : r.GetDateTime(i); }
    public static DateTime? DTN(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? null : r.GetDateTime(i); }
    public static TimeSpan TS(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? default : (TimeSpan)r.GetValue(i); }
    public static byte[] Bin(this SqlDataReader r, string c) { var i = r.GetOrdinal(c); return r.IsDBNull(i) ? [] : (byte[])r.GetValue(i); }
}
