// 1.3: closing the window (the X, Alt+F4) quits without crashing - Quit used to close the window again while WPF was
// still closing it ("Cannot ... Close ... while a Window is closing"). Fakes only; nothing real is touched.
using System;
using System.Windows;
using System.Windows.Threading;

namespace HallowPrinter.Tests
{
    public static partial class Run
    {
        static void CloseQuits()
        {
            var c = new Controller(new World { Sys = new FakePrinterSystem(), Net = new DemoNet(), Udp = new NoUdp(), Mdns = new FakeMdns(), Wia = new FakeWia(), Elevator = new FakeElevator(new FakePrinterSystem()), Games = new FakeGames() }, new PrinterSettings(), true);
            {   // Close to tray (the default): the X only hides the window
                var tw = new MainWindow(c) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 }; c.Win = tw;
                c.S.CloseToTray = true; tw.Show(); tw.Close();
                Ok(!tw.IsVisible && !c.Exiting, "1.3: with Close to tray on, the X hides the window and keeps running");
                tw.ClosingForQuit = true; tw.Close(); c.S.CloseToTray = false;
            }
            int shut = 0; c.ShutdownApp = () => shut++;
            var w = new MainWindow(c) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 }; c.Win = w;
            int closed = 0; w.Closed += (s, e) => closed++;
            Exception err = null;
            try
            {
                w.Show();
                w.Close();   // what the X does
                for (int i = 0; i < 5; i++) Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            }
            catch (Exception e) { err = e; }
            Ok(err == null, "1.3: closing the window doesn't crash" + (err != null ? " - " + err.GetType().Name + ": " + err.Message : ""));
            Ok(c.Exiting && shut == 1 && closed == 1, "1.3: closing the window quits once (window closed, app shut down)");
            if (closed == 0) { w.ClosingForQuit = true; try { w.Close(); } catch { } }
        }
    }
}