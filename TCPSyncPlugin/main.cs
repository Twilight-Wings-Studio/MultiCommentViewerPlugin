////////////////////////////////////////////////////////////////////////////////
//
// Twilight Wings
//
// (C) 2009 Twilight Wings.
//
// http://www42.tok2.com/home/lightwings/
//
////////////////////////////////////////////////////////////////////////////////

namespace TCPSyncPlugin
{
	using System;
	using System.Collections.Generic;
	using System.ComponentModel;
	using System.ComponentModel.Composition;
	using System.Net;
	using System.Net.Sockets;
	using System.Text;
	using BigoSitePlugin;
	using Common;
	using LineLiveSitePlugin;
	using MildomSitePlugin;
	using MirrativSitePlugin;
	using MixchSitePlugin;
	using Newtonsoft.Json;
	using NicoSitePlugin;
	using OpenrecSitePlugin;
	using PeriscopeSitePlugin;
	using Plugin;
	using ShowRoomSitePlugin;
	using SitePlugin;
	using TwicasSitePlugin;
	using TwitchSitePlugin;
	using WhowatchSitePlugin;
	using YouTubeLiveSitePlugin;

	static class MessageParts
	{
		/// <summary>
		/// コメント中のスタンプなどの画像URLを画像タグに変換する
		/// </summary>
		/// <param name="parts"></param>
		/// <returns></returns>
		public static string ToTextWithImageTag(this IEnumerable<IMessagePart> parts)
		{
			string s = "";
			if (parts != null) {
				foreach (var part in parts) {
					if (part is IMessageText text) {
						s += text;
					} else if (part is IMessageImage image) {
						s += $"<img={image.Url},{image.X},{image.Y},{image.Width},{image.Height},{image.Alt}>";
					} else if (part is IMessageRemoteSvg remoteSvg) {
						// 通常の絵文字がここに来る。Altが Unicode になっているのでそのまま送信する
						s += remoteSvg.Alt;
						//s += $"<svg={remoteSvg.Url},{remoteSvg.Width},{remoteSvg.Height},{remoteSvg.Alt}>";
					} else if (part is MessageSvgData svg) {
						s += svg.Data;
					} else {
						s += part.ToString();
					}
				}
			}
			return s;
		}

		/// <summary>
		/// URLテキストを画像タグに変換する
		/// </summary>
		/// <param name="imageURL"></param>
		/// <returns></returns>
		public static string ToImageTag(this string imageURL)
		{
			return $"<img={imageURL},0,0,0,0,0>";
		}

		/// <summary>
		/// ユーザーアイコン形式をユーザーアイコンタグに変換する
		/// </summary>
		/// <param name="UserIcon"></param>
		/// <returns></returns>
		public static string ToUserIconTag(this IMessageImage UserIcon)
		{
			if (UserIcon == null) {
				return "";
			}
			return $"<usericon={UserIcon.Url},{UserIcon.X},{UserIcon.Y},{UserIcon.Width},{UserIcon.Height},{UserIcon.Alt}>";
		}

		/// <summary>
		/// URLテキストをユーザーアイコンタグに変換する
		/// </summary>
		/// <param name="UserIcon"></param>
		/// <returns></returns>
		public static string ToUserIconTag(this string UserIcon)
		{
			return $"<usericon={UserIcon},0,0,0,0,{"?"}>";
		}
	}

	[Export(typeof(IPlugin))]
	public class TCPSyncPlugin : IPlugin, IDisposable
	{
		class Payload
		{
			public string type;
			public string messageId;
			public string userId;
			public string icon;
			public string name;
			public string[] comment;
			public string animatedImageURL;
			public bool IsFirstComment;
			public bool IsInitialComment;
			public DateTime postedAt;
		}

		TcpListener listener;
		List<TcpClient> tcpClients;

		private Options _options;
		ConfigView _settingsView;

		public string Name => "TCP連携 by Twilight Wings Studio -とわすた-";
		public string Description => "TCP通信によるアプリケーション間の連携を行うためのプラグインです";
		public IPluginHost Host { get; set; }

		public TCPSyncPlugin()
		{
			_options = new Options();
			tcpClients = new List<TcpClient>();
		}

		/// <summary>
		/// 
		/// </summary>
		/// <param name="PortNumber"></param>
		void OpenTCPSocket(int PortNumber)
		{
			if (!_options.IsEnabled) {
				// 無効化時は何もせず終了
				return;
			}

			listener = new TcpListener(IPAddress.Any, PortNumber);
			listener.Start();
			Console.WriteLine($"[Server] Listening on port {PortNumber}...");
		}

		/// <summary>
		/// 
		/// </summary>
		void CloseTCPSocket()
		{
			if (listener == null)
				return;
			listener.Stop();
			foreach (TcpClient client in tcpClients) {
				client.Close();
			}
			tcpClients.Clear();
		}

		/// <summary>
		/// 
		/// </summary>
		void AcceptClients()
		{
			try {
				// 不要なソケットの削除
				List<TcpClient> terminateSockets = new List<TcpClient>();
				foreach (TcpClient client in tcpClients) {
					if (!client.Connected) {
						client.Close();
						terminateSockets.Add(client);
					}
				}
				foreach (TcpClient client in terminateSockets) {
					tcpClients.Remove(client);
				}
				terminateSockets.Clear();

				// 新しく接続するソケットの許可
				while (listener.Pending()) {
					var tcpClient = listener.AcceptTcpClient();
					tcpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

					// IOControl に渡すバイト配列を作成
					// [0-3]: on/off (1 = 有効)
					// [4-7]: 最初の送信までの時間(ms)
					// [8-11]: 再送間隔(ms)
					byte[] inOptionValues = new byte[12];
					BitConverter.GetBytes((uint)1).CopyTo(inOptionValues, 0);
					BitConverter.GetBytes((uint)5000).CopyTo(inOptionValues, 4);   // 5秒で最初の probe
					BitConverter.GetBytes((uint)1000).CopyTo(inOptionValues, 8);   // 1秒間隔で再送

					tcpClient.Client.IOControl(IOControlCode.KeepAliveValues, inOptionValues, null);

					tcpClients.Add(tcpClient);
				}
			} catch (Exception ex) {
				Console.WriteLine("[Server] Error: " + ex.Message);
			}
		}

		void SendCommentData(Payload payload)
		{
			try {
				foreach (TcpClient tcpClient in tcpClients) {
					NetworkStream stream = tcpClient.GetStream();

					string json = JsonConvert.SerializeObject(payload);
					byte[] data = Encoding.UTF8.GetBytes(json);

					// クライアントに送信
					stream.Write(data, 0, data.Length);
					Console.WriteLine("[Server] Sent JSON: " + json);
				}
			} catch (Exception ex) {
				Console.WriteLine("[Server] Error: " + ex.Message);
			}
		}

		public string GetSettingsFilePath()
		{
			//ここでRemotingExceptionが発生。終了時の処理だが、既にHostがDisposeされてるのかも。
			var dir = Host.SettingsDirPath;
			return System.IO.Path.Combine(dir, $"{Name}.xml");
		}

		void IDisposable.Dispose()
		{
			//throw new NotImplementedException();
		}

		void IPlugin.OnLoaded()
		{
			try {
				var s = Host.LoadOptions(GetSettingsFilePath());
				_options.Deserialize(s);
			} catch (System.IO.FileNotFoundException) { }

			OpenTCPSocket(_options.PortNumber);
		}

		void IPlugin.OnClosing()
		{
			_settingsView?.ForceClose();
			var s = _options.Serialize();
			Host.SaveOptions(GetSettingsFilePath(), s);
			CloseTCPSocket();
		}

		/// <summary>
		/// 
		/// </summary>
		/// <param name="message"></param>
		/// <param name="messageMetadata"></param>
		void IPlugin.OnMessageReceived(ISiteMessage message, IMessageMetadata messageMetadata)
		{
			if (!_options.IsEnabled || messageMetadata.IsNgUser || messageMetadata.IsInitialComment || (messageMetadata.Is184 && !_options.Want184Read))
				return;

			Payload payload = GetData(message, _options);
			payload.IsFirstComment = messageMetadata.IsFirstComment; // その接続で最初のコメント
			payload.IsInitialComment = messageMetadata.IsInitialComment; // そのユーザーのチャンネルでの最初のコメント

			// nameがnullでは無い場合かつUser.Nicknameがある場合はNicknameを採用
			if (!string.IsNullOrEmpty(payload.name) &&
				messageMetadata.User != null &&
				!string.IsNullOrEmpty(messageMetadata.User.Nickname)) {
				payload.name = messageMetadata.User.Nickname;
			}

			// 
			if (_options.IsReadHandleName && !string.IsNullOrEmpty(payload.name)) {
				if (_options.IsAppendNickTitle) {
					payload.name += _options.NickTitle;
				}
			}

			// 
			AcceptClients();
			// 送信
			SendCommentData(payload);
		}

		/// <summary>
		/// 
		/// </summary>
		/// <param name="isTopmost"></param>
		void IPlugin.OnTopmostChanged(bool isTopmost)
		{
			if (_settingsView != null) {
				_settingsView.Topmost = isTopmost;
			}
		}

		/// <summary>
		/// 
		/// </summary>
		void IPlugin.ShowSettingView()
		{
			if (_settingsView == null) {
				_settingsView = new ConfigView {
					DataContext = new ConfigViewModel(_options)
				};
				_settingsView.Closing += OnClosingSettingView;
			}
			_settingsView.Topmost = Host.IsTopmost;
			_settingsView.Left = Host.MainViewLeft;
			_settingsView.Top = Host.MainViewTop;

			_settingsView.Show();
		}

		/// <summary>
		/// 
		/// </summary>
		void OnClosingSettingView(object sender, CancelEventArgs e)
		{
			if (!e.Cancel) {
				// e.Cancel = true;の時が通常の閉じる
				return;
			}

			if (!_options.IsEnabled) {
				// 無効化時はリッスンソケットとクライアントソケットを閉じて終了
				CloseTCPSocket();
				return;
			}

			if (listener == null) {
				// まだリッスンソケットが無い時はリッスンソケットを作って終了
				OpenTCPSocket(_options.PortNumber);
				return;
			}

			// ポートが変わってたら作り直す
			_options.PortNumber = Math.Max(49152, Math.Min(65535, _options.PortNumber));
			_settingsView.PortNumber.Text = _options.PortNumber.ToString();

			int port = ((IPEndPoint)listener.LocalEndpoint).Port;
			if (port != _options.PortNumber) {
				// 設定後にポート番号が異なる時、リッスンソケットを作り直す
				CloseTCPSocket();
				OpenTCPSocket(_options.PortNumber);
			}
		}

		/// <summary>
		/// 
		/// </summary>
		/// <param name="msg"></param>
		/// <param name="opt"></param>
		/// <returns></returns>
		static Payload GetData(ISiteMessage msg, Options opt)
		{
			Payload payload = null;

			if (msg is IYouTubeLiveMessage youTubeLiveMessage) {
				payload = GetYouTubeLiveData(youTubeLiveMessage);
			} else if (msg is IOpenrecMessage openrecMessage) {
				payload = GetOpenrecData(openrecMessage);
			} else if (msg is IMixchMessage mixchMessage) {
				payload = GetMixchData(mixchMessage);
			} else if (msg is ITwitchMessage twitchMessage) {
				payload = GetTwitchData(twitchMessage);
			} else if (msg is INicoMessage NicoMessage) {
				payload = GetNicoData(NicoMessage);
			} else if (msg is ITwicasMessage twicasMessage) {
				payload = GetTwicasData(twicasMessage);
			} else if (msg is IWhowatchMessage whowatchMessage) {
				payload = GetWhowatchData(whowatchMessage);
			} else if (msg is IMirrativMessage mirrativMessage) {
				payload = GetMirrativData(mirrativMessage);
			} else if (msg is IShowRoomMessage showroomMessage) {
				payload = GetShowRoomData(showroomMessage);
			} else if (msg is IBigoMessage bigoMessage) {
				payload = GetBigoData(bigoMessage);
			} else if (msg is ILineLiveMessage lineLiveMessage) {
				payload = GetLineLiveData(lineLiveMessage); // サ終
			} else if (msg is IPeriscopeMessage PeriscopeMessage) {
				payload = GetPeriscope(PeriscopeMessage); // サ終
			} else if (msg is IMildomMessage MildomMessage) {
				payload = GetMildomData(MildomMessage); // サ終
			}

			return payload;
		}

		/// <summary>
		/// YouTube
		/// </summary>
		static Payload GetYouTubeLiveData(IYouTubeLiveMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.YouTubeLiveMessageType.ToString();
			switch (message.YouTubeLiveMessageType) {
			case YouTubeLiveMessageType.Connected:
				comment = new string[] { (message as IYouTubeLiveConnected).Text };
				break;
			case YouTubeLiveMessageType.Disconnected:
				comment = new string[] { (message as IYouTubeLiveDisconnected).Text };
				break;
			case YouTubeLiveMessageType.Comment:
				{
					var detail = message as IYouTubeLiveComment;
					messageId = detail.Id;
					userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.CommentItems.ToTextWithImageTag() };
					postedAt = detail.PostedAt;
				}
				break;
			case YouTubeLiveMessageType.Superchat:
				{
					var detail = message as IYouTubeLiveSuperchat;
					messageId = detail.Id;
					userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.PurchaseAmount, detail.CommentItems.ToTextWithImageTag() };
					postedAt = detail.PostedAt;
				}
				break;
			case YouTubeLiveMessageType.PaidSticker:
				{
					var detail = message as IYouTubeLivePaidSticker;
					messageId = detail.Id;
					userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.StickerTooltip, detail.PurchaseAmount };
					animatedImage = detail.StickerUrl;
					postedAt = detail.PostedAt;
				}
				break;
			case YouTubeLiveMessageType.SponsorshipsGiftPurchaseAnnouncement:
				{
					var detail = message as IYouTubeLiveSponsorshipsGiftPurchaseAnnouncement;
					messageId = detail.Id;
					userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.MessageItems.ToTextWithImageTag() };
					postedAt = detail.PostedAt;
				}
				break;
			case YouTubeLiveMessageType.Membership:
				{
					var detail = message as IYouTubeLiveMembership;
					messageId = detail.Id;
					userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					var HeaderPrimaryTextItems = detail.HeaderPrimaryTextItems.ToTextWithImageTag();
					var HeaderSubTextItems = detail.HeaderSubTextItems.ToTextWithImageTag();
					var c = detail.CommentItems.ToTextWithImageTag();
					comment = new string[] { HeaderPrimaryTextItems, HeaderSubTextItems, c };
					postedAt = detail.PostedAt;
				}
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// Twitch
		/// </summary>
		static Payload GetTwitchData(ITwitchMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			var pairs = message.Raw.Split(';');

			var RawTable = new Dictionary<string, string>();

			foreach (var pair in pairs) {
				var kv = pair.Split('=');
				if (kv.Length == 2) {
					RawTable[kv[0].Trim()] = kv[1].Trim();
				}
			}
			/*
			 {[@badge-info, ]}
{[badges, ]}
{[color, #FF69B4]}
{[display-name, hihingahin2]}
{[emotes, ]}
{[first-msg, 0]}
{[flags, ]}
{[id, 94cd4287-637e-4f80-97d8-e935be1ecb25]}
{[mod, 0]}
{[returning-chatter, 0]}
{[room-id, 545050196]}
{[subscriber, 0]}
{[tmi-sent-ts, 1758618921570]}
{[turbo, 0]}
{[user-id, 1279115915]}
{[user-type, :hihingahin2!hihingahin2@hihingahin2.tmi.twitch.tv PRIVMSG #kato_junichi0817 :いつも通りのムラゲのヴァロでした]}
			 
			 */

			type = message.SiteType.ToString() + "+" + message.TwitchMessageType.ToString();
			switch (message.TwitchMessageType) {
			case TwitchMessageType.Connected:
				comment = new string[] { (message as ITwitchConnected).Text };
				break;
			case TwitchMessageType.Disconnected:
				comment = new string[] { (message as ITwitchDisconnected).Text };
				break;
			case TwitchMessageType.Comment:
				{
					var detail = message as ITwitchComment;
					messageId = detail.Id;
					userId = detail.UserName;
					icon = detail.UserIcon.ToUserIconTag(); // Twitchにはユーザーアイコンが無いかも
					if (string.IsNullOrEmpty(RawTable["color"])) {
						name = detail.DisplayName;
					} else {
						name = $"<color={RawTable["color"]}>{detail.DisplayName}</color>";
					}
					comment = new string[] { detail.CommentItems.ToTextWithImageTag() };
					if (DateTime.TryParse(detail.PostTime, out var result)) {
						postedAt = result;
					}
				}
				break;
			case TwitchMessageType.Notice:
				name = "Notice";
				comment = new string[] { (message as ITwitchNotice).Message };
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// ニコニコ動画
		/// </summary>
		static Payload GetNicoData(INicoMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.NicoMessageType.ToString();
			switch (message.NicoMessageType) {
			case NicoMessageType.Connected:
				comment = new string[] { (message as INicoConnected).Text };
				break;
			case NicoMessageType.Disconnected:
				comment = new string[] { (message as INicoDisconnected).Text };
				break;
			case NicoMessageType.Comment:
				{
					var detail = message as INicoComment;
					messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.UserName;
					comment = new string[] { detail.Text };
					postedAt = detail.PostedAt;
				}
				break;
			case NicoMessageType.Item:
				{
					var detail = message as INicoGift;
					//messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = "-";
					comment = new string[] { $"{detail.ItemName}({detail.ItemCount})", detail.Text };
				}
				break;
			case NicoMessageType.Ad:
				{
					var detail = message as INicoAd;
					//messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.RoomName;
					comment = new string[] { detail.Text };
					postedAt = detail.PostedAt;
				}
				break;
			case NicoMessageType.Spi:
				{
					var detail = message as INicoSpi;
					userId = detail.UserId;
					comment = new string[] { detail.Text };
					postedAt = detail.PostedAt;
				}
				break;
			case NicoMessageType.Emotion:
				{
					var detail = message as INicoEmotion;
					//messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					//name = detail.UserName;
					comment = new string[] { detail.Content };
					postedAt = detail.PostedAt;
				}
				break;
			case NicoMessageType.Kick:
				break;
			case NicoMessageType.Info:
				break;
			case NicoMessageType.Ignored:
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// ツイキャス
		/// </summary>
		static Payload GetTwicasData(ITwicasMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.TwicasMessageType.ToString();
			switch (message.TwicasMessageType) {
			case TwicasMessageType.Connected:
				comment = new string[] { (message as ITwicasConnected).Text };
				break;
			case TwicasMessageType.Disconnected:
				comment = new string[] { (message as ITwicasDisconnected).Text };
				break;
			case TwicasMessageType.Comment:
				{
					var detail = message as ITwicasComment;
					messageId = detail.Id;
					userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.UserName;
					comment = new string[] { detail.CommentItems.ToTextWithImageTag() };
					if (DateTime.TryParse(detail.PostTime, out var result)) {
						postedAt = result;
					}
				}
				break;
			case TwicasMessageType.Item:
				{
					var detail = message as ITwicasItem;
					//messageId = detail.Id;
					userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.UserName;
					comment = new string[] { detail.ItemName, detail.CommentItems.ToTextWithImageTag() };
					//if (DateTime.TryParse(detail.PostTime, out var result)) {
					//	postedAt = result;
					//}
				}
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// OpenRec
		/// </summary>
		static Payload GetOpenrecData(IOpenrecMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.OpenrecMessageType.ToString();
			switch (message.OpenrecMessageType) {
			case OpenrecMessageType.Connected:
				name = null;
				comment = new string[] { (message as IOpenrecConnected).Text };
				break;
			case OpenrecMessageType.Disconnected:
				name = null;
				comment = new string[] { (message as IOpenrecDisconnected).Text };
				break;
			case OpenrecMessageType.Comment:
				{
					var detail = message as IOpenrecComment;
					messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.MessageItems.ToTextWithImageTag() };
					postedAt = detail.PostTime;
				}
				break;
			case OpenrecMessageType.Stamp:
				{
					var detail = message as IOpenrecStamp;
					messageId = detail.Id;
					//userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.Message };
					postedAt = detail.PostTime;
					animatedImage = detail.Stamp.Url;
				}
				break;
			case OpenrecMessageType.Yell:
				{
					var detail = message as IOpenrecYell;
					messageId = detail.Id;
					//userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.YellPoints, detail.Message };
					postedAt = detail.PostTime;
				}
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// Mirrativ
		/// </summary>
		static Payload GetMirrativData(IMirrativMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.MirrativMessageType.ToString();
			switch (message.MirrativMessageType) {
			case MirrativMessageType.Connected:
				comment = new string[] { (message as IMirrativConnected).Text };
				break;
			case MirrativMessageType.Disconnected:
				comment = new string[] { (message as IMirrativDisconnected).Text };
				break;
			case MirrativMessageType.Comment:
				{
					var detail = message as IMirrativComment;
					messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.UserName;
					comment = new string[] { detail.Text };
					postedAt = detail.PostedAt;
				}
				break;
			case MirrativMessageType.JoinRoom:
				{
					var detail = message as IMirrativJoinRoom;
					messageId = detail.Id;
					userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.UserName + $"({detail.OnlineViewerNum})";
					comment = new string[] { detail.Text };
					if (DateTime.TryParse(detail.PostTime, out var result)) {
						postedAt = result;
					}
				}
				break;
			case MirrativMessageType.Item:
				{
					var detail = message as IMirrativItem;
					messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.UserName;
					comment = new string[] { detail.Text };
					postedAt = detail.PostedAt;
				}
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// ミクチャ
		/// </summary>
		static Payload GetMixchData(IMixchMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			var detail = message;
			type = message.SiteType.ToString() + "+" + message.MixchMessageType.ToString();
			switch (message.MixchMessageType) {
			case MixchMessageType.Comment:
				{
					messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.MessageItems.ToTextWithImageTag() };
					postedAt = detail.PostTime;
				}
				break;
			case MixchMessageType.SuperComment:
			case MixchMessageType.Stamp:
			case MixchMessageType.PoiPoi:
			case MixchMessageType.Item:
			case MixchMessageType.CoinBox:
				{
					messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.MessageItems.ToTextWithImageTag() };
					postedAt = detail.PostTime;
				}
				break;
			case MixchMessageType.Share:
			case MixchMessageType.EnterNewbie:
			case MixchMessageType.EnterLevel:
			case MixchMessageType.Follow:
			case MixchMessageType.EnterFanclub:
				{
					messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.MessageItems.ToTextWithImageTag() };
					postedAt = detail.PostTime;
				}
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// ふわっち
		/// </summary>
		static Payload GetWhowatchData(IWhowatchMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.WhowatchMessageType.ToString();
			switch (message.WhowatchMessageType) {
			case WhowatchMessageType.Connected:
				comment = new string[] { (message as IWhowatchConnected).Text };
				break;
			case WhowatchMessageType.Disconnected:
				comment = new string[] { (message as IWhowatchDisconnected).Text };
				break;
			case WhowatchMessageType.Comment:
				{
					var detail = message as IWhowatchComment;
					messageId = detail.Id;
					userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.UserName;
					comment = new string[] { detail.Comment };
					if (DateTime.TryParse(detail.PostTime, out var result)) {
						postedAt = result;
					}
				}
				break;
			case WhowatchMessageType.Item:
				{
					var detail = message as IWhowatchItem;
					messageId = detail.Id.ToString();
					userId = detail.UserId.ToString();
					icon = detail.UserIconUrl.ToUserIconTag();
					name = detail.UserName;
					comment = new string[] { $"{detail.ItemName}({detail.ItemCount})", detail.Comment };
					postedAt = new DateTime(detail.PostedAt);
				}
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// ShowRoom
		/// </summary>
		static Payload GetShowRoomData(IShowRoomMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.ShowRoomMessageType.ToString();
			switch (message.ShowRoomMessageType) {
			case ShowRoomMessageType.Comment:
				{
					var detail = message as IShowRoomComment;
					//messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.UserName;
					comment = new string[] { detail.Text };
					postedAt = detail.PostedAt;
				}
				break;
			default:
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// Bigo
		/// </summary>
		static Payload GetBigoData(IBigoMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string comment = string.Empty;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.BigoMessageType.ToString();
			switch (message.BigoMessageType) {
			case BigoMessageType.Comment:
				{
					var detail = message as IBigoComment;
					//messageId = detail.Id;
					//userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.Name;
					comment = detail.Message;
					postedAt = detail.PostedAt;
				}
				break;
			case BigoMessageType.Gift:
				{
					var detail = message as IBigoGift;
					//messageId = detail.Id;
					//userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.Username;
					comment = $"{detail.GiftName}({detail.GiftCount})";
					animatedImage = detail.GiftImgUrl;
					//postedAt = detail.PostedAt;
				}
				break;
			default:
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = new string[] { comment },
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// LineLive(サ終)
		/// </summary>
		[Obsolete]
		static Payload GetLineLiveData(ILineLiveMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.LineLiveMessageType.ToString();
			switch (message.LineLiveMessageType) {
			case LineLiveMessageType.Connected:
				comment = new string[] { (message as ILineLiveConnected).Text };
				break;
			case LineLiveMessageType.Disconnected:
				comment = new string[] { (message as ILineLiveDisconnected).Text };
				break;
			case LineLiveMessageType.Comment: {
					var detail = message as ILineLiveComment;
					//messageId = detail.Id;
					userId = detail.UserId.ToString();
					icon = detail.UserIconUrl.ToUserIconTag();
					name = detail.DisplayName;
					comment = new string[] { detail.Text };
					postedAt = detail.PostedAt;
				}
				break;
			case LineLiveMessageType.Item: {
					var detail = message as ILineLiveItem;
					//messageId = detail.Id;
					userId = detail.UserId.ToString();
					icon = detail.UserIconUrl.ToUserIconTag();
					name = detail.DisplayName;
					comment = new string[] { detail.CommentItems.ToTextWithImageTag() };
					postedAt = detail.PostedAt;
				}
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// Mildom(サ終)
		/// </summary>
		[Obsolete]
		static Payload GetMildomData(IMildomMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.MildomMessageType.ToString();
			switch (message.MildomMessageType) {
			case MildomMessageType.Connected:
				name = null;
				comment = new string[] { (message as IMildomConnected).Text };
				break;
			case MildomMessageType.Disconnected:
				name = null;
				comment = new string[] { (message as IMildomDisconnected).Text };
				break;
			case MildomMessageType.Comment: {
					var detail = message as IMildomComment;
					//messageId = detail.Id;
					userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.UserName;
					comment = new string[] { detail.CommentItems.ToTextWithImageTag() };
					postedAt = detail.PostedAt;
				}
				break;
			case MildomMessageType.JoinRoom: {
					var detail = message as IMildomJoinRoom;
					//messageId = detail.Id;
					userId = detail.UserId;
					icon = detail.UserIcon.ToUserIconTag();
					name = detail.NameItems.ToTextWithImageTag();
					comment = new string[] { detail.CommentItems.ToTextWithImageTag() };
					postedAt = detail.PostedAt;
				}
				break;
			case MildomMessageType.Gift: {
					var detail = message as IMildomGift;
					//messageId = detail.Id;
					//userId = detail.UserId;
					//icon = detail.UserIcon.ToUserIconTag();
					name = detail.UserName;
					comment = new string[] { $"{detail.GiftName}({detail.Count})を贈りました({detail.Coins})" };
					animatedImage = detail.GiftUrl;
					postedAt = detail.PostedAt;
				}
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}

		/// <summary>
		/// Periscope(サ終)
		/// </summary>
		[Obsolete]
		static Payload GetPeriscope(IPeriscopeMessage message)
		{
			string type = string.Empty;
			string messageId = string.Empty;
			string userId = string.Empty;
			string icon = string.Empty;
			string name = string.Empty;
			string[] comment = null;
			string animatedImage = string.Empty;
			DateTime postedAt = DateTime.MinValue;

			type = message.SiteType.ToString() + "+" + message.PeriscopeMessageType.ToString();
			switch (message.PeriscopeMessageType) {
			case PeriscopeMessageType.Connected:
				comment = new string[] { (message as IPeriscopeConnected).Text };
				break;
			case PeriscopeMessageType.Disconnected:
				comment = new string[] { (message as IPeriscopeDisconnected).Text };
				break;
			case PeriscopeMessageType.Comment:
				name = (message as IPeriscopeComment).DisplayName;
				comment = new string[] { (message as IPeriscopeComment).Text };
				break;
			case PeriscopeMessageType.Join:
				name = null;
				comment = new string[] { (message as IPeriscopeJoin).Text };
				break;
			case PeriscopeMessageType.Leave:
				name = null;
				comment = new string[] { (message as IPeriscopeLeave).Text };
				break;
			}

			return new Payload {
				type = type,
				messageId = messageId,
				userId = userId,
				icon = icon,
				name = name,
				comment = comment,
				animatedImageURL = animatedImage,
				postedAt = postedAt
			};
		}
	}
}
