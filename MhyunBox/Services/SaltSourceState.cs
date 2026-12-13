using System;
using System.Collections.Generic;

namespace MhyunBox.Services;

public sealed class SaltSourceState
{
	public SaltSourceKind Kind;

	public string Name = "";

	public string Address = "";

	public List<string> AddressHistory = new List<string>();

	public bool SessionFailed;

	public bool LastOk;

	public string LastMessage = "";

	public DateTime LastAttemptUtc;

	public string? LastSalt;

	public bool Available => !SessionFailed;

	public string StatusLine
	{
		get
		{
			string state;
			if (SessionFailed)
			{
				state = "已失效(本会话跳过)";
			}
			else if (LastOk)
			{
				state = "可用";
			}
			else
			{
				state = ((LastAttemptUtc == default(DateTime)) ? "未尝试" : "上次失败");
			}
			return Name + "：" + state + (string.IsNullOrEmpty(LastMessage) ? "" : ("（" + LastMessage + "）"));
		}
	}
}
