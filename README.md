# SoundControl

Mezclador de volumen para Windows que hace cumplir tus reglas. Muestra todo el audio del PC (salidas, micrófonos y cada app) y evita que Windows, Discord o los juegos cambien el volumen por su cuenta.

## El problema

- En una llamada de Discord, el juego baja casi a 0. Lo causan la atenuación de Discord y la atenuación de comunicaciones de Windows.
- Al salir de un juego a otra ventana, el juego baja su propio volumen y no lo recupera.
- En los dos casos toca abrir el mezclador de Windows y subirlo a mano.

SoundControl detecta cada cambio que no hiciste tú y lo devuelve al valor que fijaste.

## Funciones

- **Mezclador completo**: una columna por dispositivo con su volumen general y una fila por app, con medidor de nivel, silencio e icono. Los micrófonos tienen su propia vista.
- **Candados**: bloquea el volumen de una app o de un dispositivo. Si algo lo cambia, se restaura al instante. La regla se guarda por ejecutable y sigue valiendo al volver a abrir la app.
- **Volumen máximo** y **no dejar que se silencie**, por app o por dispositivo.
- **Atenuación de Windows apagada**: impide que Windows baje los demás sonidos durante las llamadas.
- **Dispositivo predeterminado fijo**: si Windows cambia de salida al conectar algo, vuelve a la que elegiste. Opcionalmente cambia a los audífonos al conectarlos y vuelve al desconectarlos.
- **Salida por app**: por ejemplo Discord en los audífonos y el juego en los parlantes.
- **Perfiles** (por ejemplo "Juego" y "Normal") con sus propias reglas. Se activan con un atajo, desde la bandeja o al abrir una app.
- **Atajos globales**: subir, bajar o silenciar la app en primer plano o una app concreta, cambiar de salida y pausar las reglas. Funcionan dentro de los juegos y muestran un aviso breve en pantalla.
- **Registro de cambios**: qué cambió, cuándo, quién lo hizo (otra app, SoundControl o una regla) y qué se corrigió. Se puede filtrar, buscar y exportar.
- **Bandeja del sistema**: mini mezclador con clic izquierdo y menú con clic derecho. Cerrar la ventana no cierra la app.
- Tema claro, oscuro o el de Windows. Se puede usar con teclado.

SoundControl solo usa la API de audio de Windows. No inyecta nada en los juegos, así que no interfiere con sistemas antitrampas.

## Descargar

Descarga `SoundControl.exe` de la [última versión](https://github.com/Sergio101010/SoundControl/releases/latest).

El ejecutable no está firmado, así que Windows SmartScreen puede avisar la primera vez: **Más información** > **Ejecutar de todas formas**. Si prefieres, compílalo tú mismo (ver [Compilar](#compilar)).

## Requisitos

- Windows 10 o 11 de 64 bits.
- La salida por app necesita Windows 10 versión 1803 o posterior. Si no está disponible, la opción no aparece.

## Instalar

1. Copia `SoundControl.exe` a una carpeta fija, por ejemplo `%LOCALAPPDATA%\Programs\SoundControl`. No hace falta instalar .NET.
2. Ábrelo. Abajo en la ventana aparece un enlace para crear el acceso directo en el menú Inicio.
3. En Ajustes (⚙), marca **Iniciar con Windows** para que tus reglas funcionen desde que enciendes el PC.

Si después mueves el exe, ábrelo una vez desde la nueva carpeta: el inicio con Windows se actualiza solo. El acceso directo del menú Inicio hay que borrarlo y volver a crearlo.

## Uso rápido

- **Que el juego no baje en las llamadas**: en Ajustes, deja marcada la opción para que Windows no baje los demás sonidos. Después pon el candado en la fila del juego.
- **Discord**: en Configuración > Voz y vídeo, apaga su propia atenuación. SoundControl la corrige igualmente, pero así no hay tira y afloja.
- **Salida de una app**: en la fila de la app, botón **⋯** > **Salida de esta app**. Muchas apps toman la nueva salida solo al reabrir su audio. Si sigue sonando por la anterior, ciérrala y ábrela de nuevo.
- **Perfiles**: botón del perfil en la cabecera. Cada perfil guarda sus candados, límites, dispositivos fijados y salidas por app.

## Desinstalar

1. En Ajustes, desmarca **Iniciar con Windows**.
2. Devuelve a "La predeterminada de Windows" las apps a las que cambiaste la salida, porque Windows recuerda esa elección por su cuenta.
3. Clic derecho en el icono de la bandeja > **Salir**.
4. Borra `SoundControl.exe`, el acceso directo `SoundControl` del menú Inicio y, si no quieres conservar tus ajustes, la carpeta `%APPDATA%\SoundControl`.

## Configuración y registro

| Qué | Dónde |
|---|---|
| Ajustes, reglas, perfiles y atajos | `%APPDATA%\SoundControl\config.json` |
| Registro de cambios (un archivo por día) | `%APPDATA%\SoundControl\logs\` |

Desde Ajustes puedes **exportar**, **importar** o **restaurar los valores por defecto**. Antes de importar o restaurar, la configuración actual se guarda junto a `config.json` como `config.antes-de-...json`. Si `config.json` se daña, se aparta con otro nombre y la app arranca con la configuración por defecto.

## Compilar

Necesita el SDK de .NET 10.

```powershell
dotnet build SoundControl.slnx
dotnet test SoundControl.slnx
.\publish.ps1
```

`publish.ps1` pasa las pruebas y genera `dist\SoundControl.exe`: un único archivo autocontenido para Windows x64. Para cambiar la versión: `.\publish.ps1 -Version 1.1.0`. Si SoundControl está abierto desde `dist`, hay que cerrarlo antes de publicar.

## Estructura

```
SoundControl.slnx
├── src/
│   ├── SoundControl.Core/       Motor de audio y reglas, sin interfaz
│   │   ├── Audio/               Dispositivos, sesiones, eventos, salida por app
│   │   ├── Interop/             Interfaces COM de Core Audio y de políticas de audio
│   │   ├── Rules/               Candados, límites, perfiles automáticos, atenuación de Windows
│   │   ├── Config/              config.json, perfiles, atajos, inicio con Windows
│   │   └── Logging/             Archivo de registro y agrupación de eventos
│   └── SoundControl.App/        Aplicación WPF
│       ├── Services/            Reglas, bandeja, atajos, tema, dispositivo predeterminado
│       ├── ViewModels/          Estado de la interfaz (MVVM)
│       ├── Themes/              Paletas clara y oscura, estilos y plantillas
│       ├── Controls/            Selector de atajos
│       └── Behaviors/           Rueda del ratón en los controles y menús con teclado
├── tests/
│   └── SoundControl.Core.Tests/ Pruebas xUnit de la lógica, sin depender del hardware
└── publish.ps1                  Genera el ejecutable para distribuir
```

`Core` no sabe nada de la interfaz: la app WPF se suscribe a sus eventos. Así el motor se prueba solo y la interfaz se puede cambiar sin tocarlo.

## Cómo funciona

```
Windows (Core Audio) ── aviso de cambio ──► AudioEngine (hilo MTA propio)
                                              ├─► registro: hora, app, antes → después, origen
                                              ├─► reglas: ¿rompe un candado o un límite? ─► restaura el valor
                                              └─► interfaz: actualiza los controles
```

- **Saber quién cambió qué**: cada cambio que hace SoundControl lleva una marca propia (el *event context* de Core Audio). Así distingue sus cambios de los externos y no entra en un bucle restaurándose a sí mismo.
- **Hilos**: todo el trabajo con Core Audio ocurre en un hilo MTA dedicado, porque Windows solo avisa de sesiones nuevas en MTA. Los eventos llegan a la interfaz por el `Dispatcher` de WPF.
- **Peleas con otra app**: si algo cambia el mismo volumen muchas veces seguidas, SoundControl restaura como mucho una vez por segundo y lo anota en el registro.
- **Apps con varios procesos** (Chrome, Discord): las sesiones se agrupan por ejecutable y la regla se aplica a todas.
- **APIs no documentadas**: el cambio de dispositivo predeterminado (`IPolicyConfig`) y la salida por app (`IAudioPolicyConfigFactory`) no son públicas. Están aisladas, se piden con el identificador de cada versión de Windows y, si fallan, la función se desactiva en lugar de romper la app.
- **Consumo**: todo funciona por eventos. Los medidores de nivel solo se leen con la ventana o el mini mezclador visibles.

## Fuera del alcance

- Ecualizador o efectos de audio (requieren un controlador APO o un dispositivo virtual).
- Mezclar varias salidas en una o crear dispositivos virtuales.
- macOS y Linux.

## Licencia

[MIT](LICENSE).
