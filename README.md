<div align="center">

<img src="Voxa/logo.png" alt="Voxa" width="140">

# Voxa

**Grabadora de voz y estudio de guiones con teleprompter para Windows.**
Un solo `.exe`, sin instalador, sin conexión a internet. Hecho con C# y WPF.

</div>

---

## Qué hace

- **Grabadora:** micrófono con medidor de nivel, detección de saturación, escucha en vivo con auriculares, biblioteca de grabaciones y ajustes del micrófono.
- **Mejoras de audio:** quitar graves y rumor, reducir ruido de fondo, igualar volumen (compresor), recortar silencios, normalizar o ajustar al **estándar de YouTube (−14 LUFS)**, fundidos y medidor LUFS integrado.
- **Guion y análisis:** pegas un guion (texto libre o `.srt`), eliges duración objetivo y lector, y Voxa te dice si vas a tener que leer más rápido de lo normal, qué frases son problemáticas y cómo respirar entre ellas.
- **Teleprompter:** la palabra que toca se resalta al ritmo del guion, con pausas marcadas y palabras importantes subrayadas. Puedes grabar cada lectura como una **toma** y Voxa guarda sus **subtítulos `.srt`** al lado, ya listos para YouTube.
- **Informe:** diferencia de tu voz con el ritmo previsto frase por frase, correcciones y práctica dirigida.
- **Editor de tomas:** recortar, borrar trozos, silenciar, acortar silencios largos, marcadores con notas y deshacer o rehacer.
- **MP3 y volumen de YouTube:** grabar directo en MP3 o exportar cualquier grabación.
- **Bandeja y atajos globales:** Voxa vive junto al reloj y puedes grabar desde cualquier programa con `Ctrl+Alt+R`, pausar con `Ctrl+Alt+P` y poner un marcador con `Ctrl+Alt+K`.

## Requisitos

- Windows 10 u 11, 64 bits.
- Nada más: el `.exe` incluye .NET, PortAudio y Media Foundation.

## Cómo usarlo

1. Descarga `Voxa.exe` de la pestaña [Releases](../../releases) o compílalo tú mismo.
2. Doble clic. La primera vez Windows puede mostrar un aviso de SmartScreen porque el `.exe` no está firmado; **Más información → Ejecutar de todas formas**.
3. Las grabaciones se guardan en `Carpeta personal\Grabaciones Voxa` (se puede cambiar en Ajustes).

### Atajos dentro de Voxa

| Tecla | Acción |
|---|---|
| `Ctrl+R` | Grabar o detener |
| `Ctrl+P` | Pausar |
| `M` | Marcador |
| `Espacio` | Reproducir |
| `F11` | Pantalla completa (teleprompter) |

### Atajos globales (desde cualquier programa)

| Tecla | Acción |
|---|---|
| `Ctrl+Alt+R` | Grabar o detener |
| `Ctrl+Alt+P` | Pausar |
| `Ctrl+Alt+K` | Añadir marcador |

## Compilar desde el código

Necesitas el [SDK de .NET 10](https://dotnet.microsoft.com/download) o superior.

```bash
cd Voxa
dotnet publish -c Release -o publicar
```

El `.exe` autocontenido queda en `publicar\Voxa.exe` (unos 70 MB).

## Arquitectura

```
Voxa/
  Core/        Audio (DSP, LUFS, MP3), parseo de guiones, configuración
  Audio/       Captura WASAPI, reproducción, monitor en vivo, MP3
  Ui/          Controles dibujados: logo, botón de grabar, ondas, teleprompter
  MainWindow.cs    Ventana principal, grabadora, biblioteca, ajustes, bandeja
  Studio.cs    Pestañas Guion, Análisis, Teleprompter e Informe
  EditorPage.cs    Editor de tomas con marcadores y deshacer
  Dialogs.cs   Diálogos oscuros con el estilo de la app
  App.xaml     Tema y estilos (paleta oscura)

CoreTests/    Pruebas del núcleo (dotnet run)
```

El núcleo es puro C# multiplataforma sin dependencias de Windows, así que las 80+ pruebas unitarias corren igual en Linux o macOS.

## Dependencias

- [NAudio](https://github.com/naudio/NAudio) — captura y reproducción WASAPI y MP3 vía Media Foundation.
- [.NET 10 / WPF](https://dotnet.microsoft.com/) — ventana nativa de Windows.

## Licencia

MIT. Ver [LICENSE](LICENSE).
