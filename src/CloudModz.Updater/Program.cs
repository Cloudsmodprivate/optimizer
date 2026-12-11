using CloudModz.Updater;

try
{
    return UpdaterApplication.Run(args);
}
catch (Exception ex)
{
    try
    {
        Console.Error.WriteLine("CloudModzUpdater: error no controlado: " + ex.Message);
    }
    catch (Exception)
    {
        // Sin consola: solo queda el código de salida.
    }

    return 1;
}
