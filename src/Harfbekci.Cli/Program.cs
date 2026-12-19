using Harfbekci.Cli;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
Console.InputEncoding = new System.Text.UTF8Encoding(false);
return CliApp.Run(args, Console.In, Console.Out, Console.Error, Directory.GetCurrentDirectory());
