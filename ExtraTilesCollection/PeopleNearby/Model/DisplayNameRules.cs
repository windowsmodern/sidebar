using System;
using System.Globalization;
using System.Text;

namespace WindowsModern.PeopleNearby
{
	/// <summary>
	/// Validation shared by local presence options and incoming untrusted names.
	/// Rules intentionally follow lh 4093 (non-empty, UTF-16 length &lt; 64, no NUL), plus
	/// protection against control characters, bidi/format tricks and invalid UTF-16.
	/// </summary>
	internal static class DisplayNameRules
	{
		internal const int MaxUtf16Length = 63;
		internal const int MaxUtf8Bytes = 192;
		private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding (false, true);
		internal static readonly string FallbackName = Fallback ();

		private static string Fallback ()
		{
			try
			{
				var user = Environment.UserName;
				if (!string.IsNullOrEmpty (user)) return Sanitize (user, "anonymous");
			}
			catch
			{
			}
			return "anonymous";
		}

		internal static bool IsAllowedCharacter (string value, ref int index)
		{
			char c = value[index];
			if (char.IsHighSurrogate (c))
			{
				if (index + 1 >= value.Length || !char.IsLowSurrogate (value[index + 1])) return false;
				index++;
				return true;
			}
			if (char.IsLowSurrogate (c) || c == '\0' || char.IsControl (c)) return false;
			UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory (c);
			if (cat == UnicodeCategory.Format || cat == UnicodeCategory.LineSeparator ||
				cat == UnicodeCategory.ParagraphSeparator || cat == UnicodeCategory.OtherNotAssigned ||
				cat == UnicodeCategory.PrivateUse || cat == UnicodeCategory.Surrogate)
				return false;
			return true;
		}

		/// <summary>Strict check for names arriving from the network or from system APIs.</summary>
		internal static bool IsSafe (string value)
		{
			if (string.IsNullOrEmpty (value)) return false;
			if (value.Length > MaxUtf16Length) return false;
			for (int i = 0; i < value.Length; i++)
			{
				if (!IsAllowedCharacter (value, ref i)) return false;
			}
			try
			{
				if (StrictUtf8.GetByteCount (value) > MaxUtf8Bytes) return false;
			}
			catch (EncoderFallbackException)
			{
				return false;
			}
			return true;
		}

		/// <summary>Returns a safe, bounded display name for local/untrusted input; never returns null/empty.</summary>
		internal static string Sanitize (string value, string fallback)
		{
			if (string.IsNullOrEmpty (value)) return fallback ?? "anonymous";
			var sb = new StringBuilder (Math.Min (value.Length, MaxUtf16Length));
			for (int i = 0; i < value.Length && sb.Length < MaxUtf16Length; i++)
			{
				int original = i;
				if (!IsAllowedCharacter (value, ref i)) continue;
				if (char.IsHighSurrogate (value[original]) && sb.Length + 2 > MaxUtf16Length) break;
				sb.Append (value, original, i - original + 1);
			}
			string cleaned = sb.ToString ().Trim ();
			while (cleaned.Length > 0 && Encoding.UTF8.GetByteCount (cleaned) > MaxUtf8Bytes)
				cleaned = cleaned.Substring (0, cleaned.Length - 1).TrimEnd ();
			if (cleaned.Length == 0) return fallback ?? "anonymous";
			return IsSafe (cleaned) ? cleaned : (fallback ?? "anonymous");
		}
	}
}
