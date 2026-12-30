using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace ApexOverflowNative;

// Recovered from local lightweight build ApexOverflowNative.dll (2026-12-23).

public static class NetworkInviteCode
{
	public const string Prefix = "APEX";

	private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

	public static string Encode(string address, int port)
	{
		if (!TryNormalizeAddress(address, out string address2))
		{
			throw new ArgumentException("Invalid IPv4 address", "address");
		}
		if ((port <= 0 || port > 65535) ? true : false)
		{
			throw new ArgumentOutOfRangeException("port");
		}
		byte[] addressBytes = IPAddress.Parse(address2).GetAddressBytes();
		Span<byte> span = stackalloc byte[6];
		addressBytes.AsSpan().CopyTo(span);
		span[4] = (byte)(port >> 8);
		span[5] = (byte)port;
		ulong num = 0uL;
		Span<byte> span2 = span;
		for (int i = 0; i < span2.Length; i++)
		{
			byte b = span2[i];
			num = (num << 8) | b;
		}
		num = (num << 12) | (Crc16(span) & 0xFFF);
		Span<char> span3 = stackalloc char[12];
		for (int j = 0; j < span3.Length; j++)
		{
			span3[j] = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"[(int)((num >> (span3.Length - 1 - j) * 5) & 0x1F)];
		}
		return $"{"APEX"}-{new string(span3.Slice(0, 4))}-{new string(span3.Slice(4, 4))}-{new string(span3.Slice(8))}";
	}

	public static bool TryDecode(string? input, out string address, out int port, out string error)
	{
		address = "";
		port = 0;
		error = "";
		StringBuilder stringBuilder = new StringBuilder();
		string text;
		if (!string.IsNullOrEmpty(input))
		{
			text = input;
			foreach (char c in text)
			{
				if (char.IsLetterOrDigit(c))
				{
					stringBuilder.Append(char.ToUpperInvariant(c));
				}
			}
		}
		if (stringBuilder.Length == 0)
		{
			error = "请输入邀请码。";
			return false;
		}
		string text2 = stringBuilder.ToString();
		if (text2.Length == 16 && text2.StartsWith("APEX", StringComparison.Ordinal))
		{
			text2 = text2.Substring("APEX".Length);
		}
		if (text2.Length != 12)
		{
			error = "邀请码格式不正确，应为 APEX-XXXX-XXXX-XXXX。";
			return false;
		}
		ulong num = 0uL;
		text = text2;
		int i;
		for (i = 0; i < text.Length; i++)
		{
			int num2 = DecodeChar(text[i]);
			if (num2 < 0)
			{
				error = "邀请码包含无效字符，请重新复制完整邀请码。";
				return false;
			}
			num = (num << 5) | (uint)num2;
		}
		uint num3 = (uint)(num & 0xFFF);
		num >>= 12;
		Span<byte> span = stackalloc byte[6];
		for (int num4 = span.Length - 1; num4 >= 0; num4--)
		{
			span[num4] = (byte)num;
			num >>= 8;
		}
		if (num != 0L || (Crc16(span) & 0xFFF) != num3)
		{
			error = "邀请码校验失败，请检查是否复制完整或输入有误。";
			return false;
		}
		byte[] array = new byte[4];
		span.Slice(0, 4).CopyTo(array);
		if (!TryNormalizeAddress(new IPAddress(array).ToString(), out address))
		{
			error = "邀请码中的主机地址无效。";
			return false;
		}
		port = (span[4] << 8) | span[5];
		i = port;
		if ((i <= 0 || i > 65535) ? true : false)
		{
			error = "邀请码中的端口无效。";
			return false;
		}
		return true;
	}

	public static bool TryNormalizeAddress(string? input, out string address)
	{
		address = "";
		if (string.IsNullOrWhiteSpace(input))
		{
			return false;
		}
		if (!IPAddress.TryParse(input.Trim(), out IPAddress? address2) || address2.AddressFamily != AddressFamily.InterNetwork)
		{
			return false;
		}
		byte[] addressBytes = address2.GetAddressBytes();
		if (addressBytes[0] == 0 || addressBytes[0] >= 224)
		{
			return false;
		}
		address = address2.ToString();
		return true;
	}

	public static string? DetectLanAddress() => DetectAddress(true) ?? DetectAddress(false);

	public static string? DetectAddress(bool tailscale)
	{
		try
		{
			string? result = null;
			int num = int.MinValue;
			NetworkInterface[] allNetworkInterfaces = NetworkInterface.GetAllNetworkInterfaces();
			foreach (NetworkInterface networkInterface in allNetworkInterfaces)
			{
				bool isTail = (networkInterface.Name + " " + networkInterface.Description).Contains("Tailscale", StringComparison.OrdinalIgnoreCase);
				if (isTail != tailscale) continue;
				bool flag = networkInterface.OperationalStatus != OperationalStatus.Up;
				if (!flag)
				{
					NetworkInterfaceType networkInterfaceType = networkInterface.NetworkInterfaceType;
					bool flag2 = ((networkInterfaceType == NetworkInterfaceType.Loopback || (!isTail && networkInterfaceType == NetworkInterfaceType.Tunnel)) ? true : false);
					flag = flag2;
				}
				if (flag)
				{
					continue;
				}
				try
				{
					IPInterfaceProperties iPProperties = networkInterface.GetIPProperties();
					bool flag3 = false;
					foreach (GatewayIPAddressInformation gatewayAddress in iPProperties.GatewayAddresses)
					{
						if (gatewayAddress.Address.AddressFamily == AddressFamily.InterNetwork && !gatewayAddress.Address.Equals(IPAddress.Any))
						{
							flag3 = true;
							break;
						}
					}
					switch (networkInterface.NetworkInterfaceType)
					{
					case NetworkInterfaceType.Ethernet:
					case NetworkInterfaceType.FastEthernetT:
					case NetworkInterfaceType.FastEthernetFx:
					case NetworkInterfaceType.Wireless80211:
					case NetworkInterfaceType.GigabitEthernet:
						flag = true;
						break;
					default:
						flag = false;
						break;
					}
					bool flag4 = flag;
					foreach (UnicastIPAddressInformation unicastAddress in iPProperties.UnicastAddresses)
					{
						if (unicastAddress.Address.AddressFamily != AddressFamily.InterNetwork || !TryNormalizeAddress(unicastAddress.Address.ToString(), out string address))
						{
							continue;
						}
						byte[] addressBytes = unicastAddress.Address.GetAddressBytes();
						if (isTail && (addressBytes[0] != 100 || addressBytes[1] is < 64 or > 127)) continue;
						if (addressBytes[0] != 169 || addressBytes[1] != 254)
						{
							int num2 = (flag4 ? 100 : 20);
							if (addressBytes[0] == 10 || (addressBytes[0] == 192 && addressBytes[1] == 168) || (addressBytes[0] == 172 && addressBytes[1] >= 16 && addressBytes[1] <= 31))
							{
								num2 += 40;
							}
							if (flag3)
							{
								num2 += 30;
							}
							if (num2 > num)
							{
								num = num2;
								result = address;
							}
						}
					}
				}
				catch (NetworkInformationException)
				{
				}
			}
			return result;
		}
		catch (NetworkInformationException)
		{
			return null;
		}
		catch (PlatformNotSupportedException)
		{
			return null;
		}
	}

	private static int DecodeChar(char ch)
	{
		if (ch >= '0' && ch <= '9')
		{
			return ch - 48;
		}
		bool flag;
		switch (ch)
		{
		case 'O':
			return 0;
		case 'I':
		case 'L':
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			return 1;
		}
		return "0123456789ABCDEFGHJKMNPQRSTVWXYZ".IndexOf(ch);
	}

	private static uint Crc16(ReadOnlySpan<byte> payload)
	{
		uint num = 65535u;
		ReadOnlySpan<byte> readOnlySpan = payload;
		for (int i = 0; i < readOnlySpan.Length; i++)
		{
			byte b = readOnlySpan[i];
			num ^= (uint)(b << 8);
			for (int j = 0; j < 8; j++)
			{
				num = (((num & 0x8000) != 0) ? (((num << 1) ^ 0x1021) & 0xFFFF) : ((num << 1) & 0xFFFF));
			}
		}
		return num;
	}
}
