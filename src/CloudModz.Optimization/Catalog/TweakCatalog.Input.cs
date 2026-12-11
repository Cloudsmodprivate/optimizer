using CloudModz.Core.Models;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private static IEnumerable<TweakDefinition> InputTweaks()
    {
        yield return TweakBuilder.Create("input.mouse-acceleration", "Desactivar aceleración del ratón", TweakCategory.MouseOptimization)
            .About("Pone MouseSpeed, MouseThreshold1 y MouseThreshold2 en 0: movimiento 1:1 sin aceleración.")
            .Why("La memoria muscular se vuelve consistente. Imprescindible para apuntar.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Mouse", "MouseSpeed", "0")
            .StringCurrentUser(@"Control Panel\Mouse", "MouseThreshold1", "0")
            .StringCurrentUser(@"Control Panel\Mouse", "MouseThreshold2", "0")
            .Build();

        yield return TweakBuilder.Create("input.mouse-sensitivity", "Sensibilidad del ratón al máximo", TweakCategory.MouseOptimization)
            .About("Establece MouseSensitivity en 10, el valor más alto de Windows.")
            .Why("Punto de partida alto para ajustar la sensibilidad en el juego, no en Windows.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Mouse", "MouseSensitivity", "10")
            .Build();

        yield return TweakBuilder.Create("input.pointer-trails", "Desactivar estelas del puntero", TweakCategory.MouseOptimization)
            .About("Pone MouseTrails en 0 para que el cursor no deje rastro.")
            .Why("Quita un efecto que añade latencia visual al cursor.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Mouse", "MouseTrails", "0")
            .Build();

        yield return TweakBuilder.Create("input.scroll-lines", "Rueda del ratón: 3 líneas por muesca", TweakCategory.MouseOptimization)
            .About("Pone WheelScrollLines en 3.")
            .Why("Desplazamiento más ágil en documentos largos y en el navegador.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Desktop", "WheelScrollLines", "3")
            .Build();

        yield return TweakBuilder.Create("input.keyboard-repeat", "Repetición de teclado inmediata", TweakCategory.KeyboardOptimization)
            .About("Pone KeyboardDelay en 0 y KeyboardSpeed en 31: la tecla repite sin espera y a máxima velocidad.")
            .Why("Respuesta inmediata al mantener pulsada una tecla.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Keyboard", "KeyboardDelay", "0")
            .StringCurrentUser(@"Control Panel\Keyboard", "KeyboardSpeed", "31")
            .Build();

        yield return TweakBuilder.Create("input.double-click-speed", "Velocidad de doble clic ajustada", TweakCategory.MouseOptimization)
            .About("Pone DoubleClickSpeed en 500 ms.")
            .Why("Equilibrio entre doble clic accidental y doble clic fallido.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced)
            .StringCurrentUser(@"Control Panel\Mouse", "DoubleClickSpeed", "500")
            .Build();

        yield return TweakBuilder.Create("input.sticky-keys-hotkey", "Desactivar atajo de Teclas especiales", TweakCategory.KeyboardOptimization)
            .About("Pone Flags=506 en StickyKeys: el atajo de Bloq Mayús cinco veces deja de aparecer.")
            .Why("Fin del aviso que interrumpe la partida al pulsar Shift varias veces.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Accessibility\StickyKeys", "Flags", "506")
            .Build();

        yield return TweakBuilder.Create("input.filter-keys-hotkey", "Desactivar atajo de Teclas de filtro", TweakCategory.KeyboardOptimization)
            .About("Pone Flags=122 en Keyboard Response: mantener Shift derecho 8 s ya no abre el diálogo.")
            .Why("Evita que el juego se minimice por una pulsación larga.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Accessibility\Keyboard Response", "Flags", "122")
            .Build();

        yield return TweakBuilder.Create("input.toggle-keys-hotkey", "Desactivar atajo de Teclas de alternancia", TweakCategory.KeyboardOptimization)
            .About("Pone Flags=58 en ToggleKeys: Bloq Num cinco veces ya no activa el aviso sonoro.")
            .Why("Sin sonidos ni avisos durante la partida.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Accessibility\ToggleKeys", "Flags", "58")
            .Build();
    }
}
