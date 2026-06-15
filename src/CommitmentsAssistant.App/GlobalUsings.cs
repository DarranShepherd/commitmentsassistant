// Both WPF (System.Windows) and WinForms (System.Windows.Forms) are implicitly imported
// because the app hosts WPF windows and a WinForms tray icon. Disambiguate the few
// type names that collide so the rest of the code can use the short names.
global using Application = System.Windows.Application;
global using MessageBox = System.Windows.MessageBox;
global using MessageBoxButton = System.Windows.MessageBoxButton;
global using MessageBoxImage = System.Windows.MessageBoxImage;
