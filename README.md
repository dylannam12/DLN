# DLN

Autoclicker externo para Windows 10/11 de 64 bits, pensado para Minecraft Java 1.7.10 y 1.8.9 (Lunar Client u otro launcher).

**Usalo solo en un jugador, LAN, tu servidor o servidores que permitan autoclicker.** Muchos servidores lo prohíben y pueden banearte.

DLN no inyecta nada en el juego, no lee ni modifica su memoria y no intenta ocultarse. El auto refill mira la ventana de Minecraft como una captura de pantalla, que no se guarda ni sale de tu PC. Sus clics salen marcados por Windows como simulados.

## Cómo se usa

1. Abrí `DLN.exe`. No hay que instalar nada.
2. Abrí Minecraft. DLN lo detecta solo; si tenés más de uno abierto, elegilo en **Ajustes**.
3. Tocá la perla o la tecla F6. Al enderman se le iluminan los ojos cuando está encendido.
4. En el juego, mantené apretado el clic izquierdo.

| Tecla | Qué hace |
|---|---|
| F6 | Enciende en modo normal. Si algo está encendido, también blatant, lo apaga |
| F7 | Pausa, para picar bloques. Otra vez F7 para seguir, o mantenela apretada mientras picás |
| F8 | Pasa a blatant. Otra vez F8 vuelve a como estaba: normal o apagado |
| F12 | Emergencia: detiene todo. Se vuelve a encender con F6 |
| V | Auto refill: abre el inventario, llena la barra con el ítem elegido y lo cierra |

Todas se pueden cambiar en **Ajustes**, también por los botones laterales del mouse. Si alguna ya hace algo en tu juego, cambiala en DLN o en Minecraft, porque actúan las dos.

## Cuándo no hace clics

- Cuando soltás el botón.
- Si Minecraft no es la ventana activa. Al volver, hay que apretar de nuevo.
- Si se ve el cursor: chat, menús o cofres. En el inventario sí hace, si está activado.
- En pausa, apagado o después de la emergencia.

## Ajustes

- **Modo normal:** de 5 a 22 CPS. De fábrica, 20-22. El ritmo puede ser **Parejo** (velocidad fija, en el punto medio), **Por tramos** (cambia cada medio segundo o un segundo) o **Variable** (sube y baja de a poco).
- **Modo blatant:** de 23 a 50 CPS, con aviso rojo. Reemplaza al modo normal: nunca funcionan los dos a la vez. Siempre arranca apagado y no cambia tus valores normales.
- **Clics en el inventario:** si abrís el inventario con su tecla (E), sigue haciendo clic mientras mantenés el botón. Un toque corto es un clic común, para ordenar ítems. Si en Minecraft usás otra tecla para el inventario, cambiala también en **Ajustes**.
- **Auto refill:** V pasa las Splash de curación del inventario a los huecos de la barra, con el clicker prendido o apagado. DLN lee qué resource pack tenés puesto (en `.minecraft`) y toma de ahí el dibujo de la poción, así que al cambiar de pack se actualiza solo. Si el juego va lento y el inventario no aparece, toca la tecla hasta 3 veces, pero solo si el juego ya atendió el toque anterior. La pestaña **Refill** muestra el último resultado y el motivo si no hizo nada. No distingue curación I de II. Si querés otro ítem, tocá *Elegir otro ítem* en **Refill** y mostráselo en el juego. No hace nada en el chat, los menús ni los cofres. Usalo solo donde esté permitido.
- **Sonido:** tres clics generados por el programa, dos grabados de mouses reales, o **Mi sonido** para usar una grabación tuya (wav, mp3 o m4a). **Tono** lo hace más grave o más agudo. También avisa con un tono al encender y apagar.
- **Encender solo al abrir DLN:** en Ajustes, para no tener que activarlo cada vez.
- **Jitter:** mueve la mira un poco mientras hace clic y la devuelve a su lugar. Si notás que la mira se corre, desactivá "Mejorar la precisión del puntero" en la configuración del mouse de Windows.

Todo se guarda solo en `%APPDATA%\DLN\config.json`. Para volver a los valores de fábrica, cerrá DLN y borrá ese archivo.

## Problemas comunes

- **"Windows protegió su PC":** aparece porque el programa no tiene firma digital paga. Si el archivo te lo pasó una persona de confianza, tocá *Más información* y *Ejecutar de todas formas*.
- **El antivirus lo marca:** algunos desconfían de cualquier autoclicker. No desactives el antivirus; revisá el código o compilalo vos.
- **No hace clics:** fijate que esté encendido y que la ventana elegida sea la correcta. Si abriste Minecraft como administrador, Windows bloquea a DLN: abrí Minecraft normalmente.
- **Los bloques no se rompen:** cada clic reinicia el picado. Pausá con F7.

## Compilar

Con el SDK de .NET 10, abrí `compilar.bat`. El programa queda en `dist\DLN.exe`.

- `src/DLN/Core`: motor de clics, hook, sonido, jitter y configuración.
- `src/DLN`: ventana.
- `tests/DLN.Pruebas`: pruebas. Mueven el mouse, así que no hay que tocarlo mientras corren.

```
dotnet run --project tests/DLN.Pruebas -c Release -- velocidad 22 60
dotnet run --project tests/DLN.Pruebas -c Release -- seguridad
dotnet run --project tests/DLN.Pruebas -c Release -- cambios
dotnet run --project tests/DLN.Pruebas -c Release -- vision
dotnet run --project tests/DLN.Pruebas -c Release -- abrir
dotnet run --project tests/DLN.Pruebas -c Release -- jitter
dotnet run --project tests/DLN.Pruebas -c Release -- sonido
```

## Resultados medidos

En una ventana propia, con un Ryzen 5 2600 y Windows 10:

| Modo | Promedio | Mínimo por segundo | Máximo por segundo |
|---|---|---|---|
| Normal 20-22, Parejo (v1.3, 20 s) | 21,00 | 20 | 22 |
| Normal 20-22, Por tramos (v1.3, 12 s) | 21,00 | 20 | 22 |
| Normal 20-22, Variable (v1.3, 12 s) | 21,13 | 20 | 22 |
| Blatant 30 (v1.0, 60 s) | 30,03 | 29 | 31 |
| Blatant 50 (v1.3, 10 s) | 49,66 | 49 | 50 |

## Código y sonidos de terceros

Los sonidos "Corsair M65" y "Logitech G502" son grabaciones de [MechVibesPlusPlus](https://github.com/PyroCalzone/MechVibesPlusPlus), © 2021 PyroCalzone, con licencia MIT, modificadas para DLN. La licencia está en `src/DLN/Sonidos/LICENCIA.txt`.

El audio usa [NAudio](https://github.com/naudio/NAudio) 2.2.1, © Mark Heath y colaboradores, con licencia MIT.
El programa incluye .NET, de Microsoft y colaboradores, también con licencia MIT.
