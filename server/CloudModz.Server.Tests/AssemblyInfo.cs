using Xunit;

// El servidor de pruebas aplica sobrescrituras globales (ServerOptions.Configure) y fija una IP de cliente por
// fábrica: si dos hosts corren en paralelo, ambas cosas se pisan… y los tests de ServerOptions leerían opciones
// de otra prueba. La suite es corta, así que se ejecuta en serie.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
