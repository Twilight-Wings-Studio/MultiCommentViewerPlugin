using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using BigoSitePlugin;
using LineLiveSitePlugin;
using MildomSitePlugin;
using MirrativSitePlugin;
using MixchSitePlugin;
using Newtonsoft.Json;
using NicoSitePlugin;
using OpenrecSitePlugin;
using PeriscopeSitePlugin;
using Plugin;
using PluginCommon;
using ShowRoomSitePlugin;
using SitePlugin;
using TwicasSitePlugin;
using TwitchSitePlugin;
using WhowatchSitePlugin;
using YouTubeLiveSitePlugin;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.StartPanel;

namespace TCPSyncPlugin
{
	static class MessageParts
	{
		public static string ToTextWithImageURL(this IEnumerable<IMessagePart> parts)
		{
			string s = "";
			if (parts != null) {
				foreach (var part in parts) {
					if (part is IMessageText text) {
						s += text;
					} else if (part is IMessageImage image) {
						s += $"<img={image.Url},{image.X},{image.Y},{image.Width},{image.Height},{image.Alt}>";
					} else if (part is IMessageRemoteSvg remoteSvg) {
						// 通常の絵文字がここに来る。Altがそのまま Unicode になっているのでそれを送信する
						s += remoteSvg.Alt;
						//s += $"<svg={remoteSvg.Url},{remoteSvg.Width},{remoteSvg.Height},{remoteSvg.Alt}>";
					} else {

					}
				}
			}
			return s;
		}

		public static string ToTextWithIconURL(this IMessageImage UserIcon)
		{
			return $"<usericon={UserIcon.Url},{UserIcon.X},{UserIcon.Y},{UserIcon.Width},{UserIcon.Height},{UserIcon.Alt}>";
		}

		public static string ToTextWithIconURL(this string UserIcon)
		{
			return $"<usericon={UserIcon},0,0,0,0,{"?"}>";
		}
	}

	[Export(typeof(IPlugin))]
	public class TCPSyncPlugin : IPlugin, IDisposable
	{
		class Payload
		{
			public string icon;
			public string name;
			public string comment;
		}

		const int port = 50000;

		TcpListener listener;
		List<TcpClient> tcpClients;

		private Options _options;
		ConfigView _settingsView;

		public string Name => "TCP連携";
		public string Description => "TCP通信によるアプリケーション間の連携を行うためのプラグインです";
		public IPluginHost Host { get; set; }

		public TCPSyncPlugin()
		{
			_options = new Options();
			tcpClients = new List<TcpClient>();
		}

		void OpenTCPSocket()
		{
			listener = new TcpListener(IPAddress.Any, port);
			listener.Start();
			Console.WriteLine($"[Server] Listening on port {port}...");
		}

		void CloseTCPSocket()
		{
			if (listener == null)
				return;
			listener.Stop();
		}

		void AcceptClients()
		{
			// 不要なソケットの削除
			List<TcpClient> endSockets = new List<TcpClient>();
			foreach (TcpClient client in tcpClients) {
				if (!client.Connected) {
					endSockets.Add(client);
				}
			}
			foreach (TcpClient client in endSockets) {
				tcpClients.Remove(client);
			}
			endSockets.Clear();

			// 新しく接続するソケットの許可
			while (listener.Pending()) {
				tcpClients.Add(listener.AcceptTcpClient());
			}
		}

		void SendCommentData(string IconURL, string name, string comment)
		{
			try {
				AcceptClients();

				foreach (TcpClient tcpClient in tcpClients) {
					NetworkStream stream = tcpClient.GetStream();
					// JSONにするデータ
					var payload = new Payload {
						icon = IconURL,
						name = name,
						comment = comment
					};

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
			OpenTCPSocket();
		}

		void IPlugin.OnClosing()
		{
			_settingsView?.ForceClose();
			var s = _options.Serialize();
			Host.SaveOptions(GetSettingsFilePath(), s);
			CloseTCPSocket();
		}

		void IPlugin.OnMessageReceived(ISiteMessage message, IMessageMetadata messageMetadata)
		{
			if (!_options.IsEnabled || messageMetadata.IsNgUser || messageMetadata.IsInitialComment || (messageMetadata.Is184 && !_options.Want184Read))
				return;

			var (IconURL, name, comment) = GetData(message, _options);

			//nameがnullでは無い場合かつUser.Nicknameがある場合はNicknameを採用
			if (!string.IsNullOrEmpty(name) && messageMetadata.User != null && !string.IsNullOrEmpty(messageMetadata.User.Nickname)) {
				name = messageMetadata.User.Nickname;
			}

			//とりあえず何も確認せずにコメントを送信する。起動していなかったら例外が起きる。

			var dataToRead = "";//棒読みちゃんに読んでもらう文字列
			if (_options.IsReadHandleName && !string.IsNullOrEmpty(name)) {
				if (_options.IsAppendNickTitle) {
					name += _options.NickTitle;
				}

				dataToRead += name;
			}
			if (_options.IsReadComment && !string.IsNullOrEmpty(comment)) {
				if (!string.IsNullOrEmpty(dataToRead))//空欄で無い場合、つまり名前も読み上げる場合は名前とコメントの間にスペースを入れる。こうすると名前とコメントの間で一呼吸入れてくれる
				{
					dataToRead += " ";
				}
				dataToRead += comment;
			}
			if (string.IsNullOrEmpty(dataToRead)) {
				return;
			}

			// 送信
			SendCommentData(IconURL, name, comment);
		}

		void IPlugin.OnTopmostChanged(bool isTopmost)
		{
			if (_settingsView != null) {
				_settingsView.Topmost = isTopmost;
			}
		}

		void IPlugin.ShowSettingView()
		{
			if (_settingsView == null) {
				_settingsView = new ConfigView {
					DataContext = new ConfigViewModel(_options)
				};
			}
			_settingsView.Topmost = Host.IsTopmost;
			_settingsView.Left = Host.MainViewLeft;
			_settingsView.Top = Host.MainViewTop;

			_settingsView.Show();
		}

		private static (string IconURL, string name, string comment) GetData(ISiteMessage message, Options options)
		{
			string icon = null;
			string name = null;
			string comment = null;
			if (false) {
			} else if (message is IYouTubeLiveMessage youTubeLiveMessage) {
				switch (youTubeLiveMessage.YouTubeLiveMessageType) {
				case YouTubeLiveMessageType.Connected:
					// 接続メッセージ
					comment = (youTubeLiveMessage as IYouTubeLiveConnected).Text;
					break;
				case YouTubeLiveMessageType.Disconnected:
					// 切断メッセージ
					comment = (youTubeLiveMessage as IYouTubeLiveDisconnected).Text;
					break;
				case YouTubeLiveMessageType.Comment:
					icon = (youTubeLiveMessage as IYouTubeLiveComment).UserIcon.ToTextWithIconURL();
					name = (youTubeLiveMessage as IYouTubeLiveComment).NameItems.ToText();
					comment = (youTubeLiveMessage as IYouTubeLiveComment).CommentItems.ToTextWithImageURL();
					break;
				case YouTubeLiveMessageType.Superchat:
					var superChat = youTubeLiveMessage as IYouTubeLiveSuperchat;
					icon = superChat.UserIcon.ToTextWithIconURL();
					name = superChat.NameItems.ToText();
					var text = superChat.CommentItems.ToTextWithImageURL();
					var amount = superChat.PurchaseAmount;
					comment = amount + Environment.NewLine + text;
					break;
				case YouTubeLiveMessageType.Membership:
					var membership = youTubeLiveMessage as IYouTubeLiveMembership;
					icon = membership.UserIcon.ToTextWithIconURL();
					name = membership.NameItems.ToText();
					comment = membership.CommentItems.ToText();
					break;
				}
			} else if (message is IOpenrecMessage openrecMessage) {
				switch (openrecMessage.OpenrecMessageType) {
				case OpenrecMessageType.Connected:
					name = null;
					comment = (openrecMessage as IOpenrecConnected).Text;
					break;
				case OpenrecMessageType.Disconnected:
					name = null;
					comment = (openrecMessage as IOpenrecDisconnected).Text;
					break;
				case OpenrecMessageType.Comment:
					//icon = (openrecMessage as IOpenrecComment).UserIcon.ToTextWithIconURL();
					name = (openrecMessage as IOpenrecComment).NameItems.ToText();
					comment = (openrecMessage as IOpenrecComment).MessageItems.ToText();
					break;
				}
			} else if (message is IMixchMessage mixchMessage) {
				switch (mixchMessage.MixchMessageType) {
				case MixchMessageType.Comment:
					name = mixchMessage.NameItems.ToText();
					comment = mixchMessage.MessageItems.ToText();
					break;
				case MixchMessageType.SuperComment:
				case MixchMessageType.Stamp:
				case MixchMessageType.PoiPoi:
				case MixchMessageType.Item:
				case MixchMessageType.CoinBox:
					name = mixchMessage.NameItems.ToText();
					comment = mixchMessage.MessageItems.ToText();
					break;
				case MixchMessageType.Share:
				case MixchMessageType.EnterNewbie:
				case MixchMessageType.EnterLevel:
				case MixchMessageType.Follow:
				case MixchMessageType.EnterFanclub:
					comment = mixchMessage.MessageItems.ToText();
					break;
				}
			} else if (message is ITwitchMessage twitchMessage) {
				switch (twitchMessage.TwitchMessageType) {
				case TwitchMessageType.Connected:
					comment = (twitchMessage as ITwitchConnected).Text;
					break;
				case TwitchMessageType.Disconnected:
					comment = (twitchMessage as ITwitchDisconnected).Text;
					break;
				case TwitchMessageType.Comment:
					icon = (twitchMessage as ITwitchComment).UserIcon.ToTextWithIconURL();
					name = (twitchMessage as ITwitchComment).DisplayName;
					comment = (twitchMessage as ITwitchComment).CommentItems.ToTextWithImageURL();
					break;
				}
			} else if (message is INicoMessage NicoMessage) {
				switch (NicoMessage.NicoMessageType) {
				case NicoMessageType.Connected:
					comment = (NicoMessage as INicoConnected).Text;
					break;
				case NicoMessageType.Disconnected:
					comment = (NicoMessage as INicoDisconnected).Text;
					break;
				case NicoMessageType.Comment:
					name = (NicoMessage as INicoComment).UserName;
					comment = (NicoMessage as INicoComment).Text;
					break;
				case NicoMessageType.Item:
					//name = (NicoMessage as INicoItem).NameItems.ToText();
					comment = (NicoMessage as INicoGift).Text;
					break;
				case NicoMessageType.Ad:
					name = null;
					comment = (NicoMessage as INicoAd).Text;
					break;
				case NicoMessageType.Spi:
					name = null;
					comment = (NicoMessage as INicoSpi).Text;
					break;
				}
			} else if (message is ITwicasMessage twicasMessage) {
				switch (twicasMessage.TwicasMessageType) {
				case TwicasMessageType.Connected:
					comment = (twicasMessage as ITwicasConnected).Text;
					break;
				case TwicasMessageType.Disconnected:
					comment = (twicasMessage as ITwicasDisconnected).Text;
					break;
				case TwicasMessageType.Comment:
					icon = (twicasMessage as ITwicasComment).UserIcon.ToTextWithIconURL();
					name = (twicasMessage as ITwicasComment).UserName;
					comment = (twicasMessage as ITwicasComment).CommentItems.ToText();
					break;
				case TwicasMessageType.Item:
					icon = (twicasMessage as ITwicasComment).UserIcon.ToTextWithIconURL();
					name = (twicasMessage as ITwicasItem).UserName;
					comment = (twicasMessage as ITwicasItem).CommentItems.ToTextWithImageURL();
					break;
				}
			} else if (message is ILineLiveMessage lineLiveMessage) {
				switch (lineLiveMessage.LineLiveMessageType) {
				case LineLiveMessageType.Connected:
					comment = (lineLiveMessage as ILineLiveConnected).Text;
					break;
				case LineLiveMessageType.Disconnected:
					comment = (lineLiveMessage as ILineLiveDisconnected).Text;
					break;
				case LineLiveMessageType.Comment:
					icon = (lineLiveMessage as ILineLiveComment).UserIconUrl.ToTextWithIconURL();
					name = (lineLiveMessage as ILineLiveComment).DisplayName;
					comment = (lineLiveMessage as ILineLiveComment).Text;
					break;
				}
			} else if (message is IWhowatchMessage whowatchMessage) {
				switch (whowatchMessage.WhowatchMessageType) {
				case WhowatchMessageType.Connected:
					comment = (whowatchMessage as IWhowatchConnected).Text;
					break;
				case WhowatchMessageType.Disconnected:
					comment = (whowatchMessage as IWhowatchDisconnected).Text;
					break;
				case WhowatchMessageType.Comment:
					icon = (whowatchMessage as IWhowatchComment).UserIcon.ToTextWithIconURL();
					name = (whowatchMessage as IWhowatchComment).UserName;
					comment = (whowatchMessage as IWhowatchComment).Comment;
					break;
				case WhowatchMessageType.Item:
					icon = (whowatchMessage as IWhowatchItem).UserIconUrl.ToTextWithIconURL();
					name = (whowatchMessage as IWhowatchItem).UserName;
					comment = (whowatchMessage as IWhowatchItem).Comment;
					break;
				}
			} else if (message is IMirrativMessage mirrativMessage) {
				switch (mirrativMessage.MirrativMessageType) {
				case MirrativMessageType.Connected:
					comment = (mirrativMessage as IMirrativConnected).Text;
					break;
				case MirrativMessageType.Disconnected:
					comment = (mirrativMessage as IMirrativDisconnected).Text;
					break;
				case MirrativMessageType.Comment:
					name = (mirrativMessage as IMirrativComment).UserName;
					comment = (mirrativMessage as IMirrativComment).Text;
					break;
				case MirrativMessageType.JoinRoom:
					icon = (mirrativMessage as IMirrativJoinRoom).UserIcon.ToTextWithIconURL();
					name = (mirrativMessage as IMirrativJoinRoom).UserName;
					comment = (mirrativMessage as IMirrativJoinRoom).Text;
					break;
				case MirrativMessageType.Item:
					name = (mirrativMessage as IMirrativItem).UserName;
					comment = (mirrativMessage as IMirrativItem).Text;
					break;
				}
			} else if (message is IPeriscopeMessage PeriscopeMessage) {
				switch (PeriscopeMessage.PeriscopeMessageType) {
				case PeriscopeMessageType.Connected:
					comment = (PeriscopeMessage as IPeriscopeConnected).Text;
					break;
				case PeriscopeMessageType.Disconnected:
					comment = (PeriscopeMessage as IPeriscopeDisconnected).Text;
					break;
				case PeriscopeMessageType.Comment:
					name = (PeriscopeMessage as IPeriscopeComment).DisplayName;
					comment = (PeriscopeMessage as IPeriscopeComment).Text;
					break;
				case PeriscopeMessageType.Join:
					name = null;
					comment = (PeriscopeMessage as IPeriscopeJoin).Text;
					break;
				case PeriscopeMessageType.Leave:
					name = null;
					comment = (PeriscopeMessage as IPeriscopeLeave).Text;
					break;
				}
			} else if (message is IMildomMessage MildomMessage) {
				switch (MildomMessage.MildomMessageType) {
				case MildomMessageType.Connected:
					name = null;
					comment = (MildomMessage as IMildomConnected).Text;
					break;
				case MildomMessageType.Disconnected:
					name = null;
					comment = (MildomMessage as IMildomDisconnected).Text;
					break;
				case MildomMessageType.Comment:
					name = (MildomMessage as IMildomComment).UserName;
					comment = (MildomMessage as IMildomComment).CommentItems.ToTextWithImageURL();
					break;
				case MildomMessageType.JoinRoom:
					icon = (MildomMessage as IMildomJoinRoom).UserIcon.ToTextWithIconURL();
					name = null;
					comment = (MildomMessage as IMildomJoinRoom).CommentItems.ToText();
					break;
				//case MildomMessageType.Leave:
				//    if (_options.IsMildomLeave)
				//    {
				//        name = null;
				//        comment = (MildomMessage as IMildomLeave).CommentItems.ToText();
				//    }
				//    break;
				case MildomMessageType.Gift:
					name = (MildomMessage as IMildomGift).UserName;
					var giftName = ((IMildomGift)MildomMessage).GiftName;
					comment = $"{giftName}を贈りました";
					break;
				}
			} else if (message is IShowRoomMessage showroomMessage) {
				switch (showroomMessage.ShowRoomMessageType) {
				case ShowRoomMessageType.Comment:
					name = (showroomMessage as IShowRoomComment).UserName;
					comment = (showroomMessage as IShowRoomComment).Text;
					break;
				default:
					break;
				}
			} else if (message is IBigoMessage bigoMessage) {
				switch (bigoMessage.BigoMessageType) {
				case BigoMessageType.Comment:
					name = (bigoMessage as IBigoComment).Name;
					comment = (bigoMessage as IBigoComment).Message;
					break;
				default:
					break;
				}
			}
			return (icon, name, comment);
		}
	}
}
