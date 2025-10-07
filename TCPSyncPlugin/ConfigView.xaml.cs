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
	using System.ComponentModel;
	using System.Windows;

	/// <summary>
	/// Interaction logic for ConfigView.xaml
	/// </summary>
	public partial class ConfigView : Window
	{
		public ConfigView()
		{
			InitializeComponent();
			_isForceClose = false;
		}
		protected override void OnClosing(CancelEventArgs e)
		{
			if (!_isForceClose) {
				e.Cancel = true;
				Visibility = Visibility.Hidden;
			}
			base.OnClosing(e);
		}
		/// <summary>
		/// アプリの終了時にtrueにしてCloseを呼ぶとViewがCloseされる
		/// </summary>
		bool _isForceClose;
		/// <summary>
		/// Viewを閉じる。Close()は非表示になるようにしてある。
		/// </summary>
		public void ForceClose()
		{
			_isForceClose = true;
			this.Close();
		}
	}
}
