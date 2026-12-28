# Maiden Cops · R36S y R36S Max

![Dani · Maiden Kops · R36S Port](portada.webp)

**[Descargar maiden-cops-r36s.zip · v2.1 · 151,5 MiB](https://github.com/Riosporteador124/maiden-cops-r36s/releases/download/r36s-2026-12-28/maiden-cops-r36s.zip)** · [SHA-256](SHA256SUMS.txt) · [Lanzamientos](https://github.com/Riosporteador124/maiden-cops-r36s/releases)

**[Comprar Maiden Cops en Steam](https://store.steampowered.com/app/2012670/)** · Necesitas los archivos de tu propia copia de Windows. Comprueba la versión antes de instalar. El adaptador se distribuye sin el juego comercial.

> **Guarda los originales fuera de `gamedata/` y respalda tus partidas.** Tanto en Windows como en consola, el preparador elimina las copias utilizadas después de verificar la instalación. Si falla o se cancela, conserva los archivos para reanudar. Consulta `reports/source-cleanup.json` en la carpeta del port.

[Instalación](#instalación) · [Controles](#controles) · [Rendimiento](#rendimiento) · [Ayuda](#ayuda) · [Código](src/) · [Licencias](#licencias)

| Requisito | Detalle |
|---|---|
| Juego | Windows v1.2.2 · Unity 2020.3.48f1 con Mono |
| Consola | Linux AArch64 con ejecución ARMv7, OpenGL ES 3 y texturas ASTC, glibc 2.30 o posterior |
| Espacio adicional | 3,5 GiB recomendados además de la copia original |
| Partidas | `maidencops-pc/saves/` |

PortCompat contempla **DavOS**, ArkOSClone, dArkOSClone, dArkOS RE y dArkOS EN. La compatibilidad depende del kernel y del controlador gráfico. Falta validar esta entrega en todos los equipos. El perfil privado de Mali-G31 r13p0 se activa en equipos RK3326 compatibles. Los demás utilizan los gráficos del firmware.

## Instalación

1. Extrae `maiden-cops-r36s.zip` en `ports/`. Deja `Maiden Cops.sh` y `maidencops-pc/` al mismo nivel.
2. Copia las dos carpetas de Windows indicadas abajo dentro de `ports/maidencops-pc/gamedata/`. Conserva sus nombres y evita una carpeta intermedia.
3. **En consola**, abre Maiden Cops desde Ports y espera a que termine la preparación. **En Windows x64**, ejecuta `maidencops-pc/Preparar en Windows.cmd` y copia la carpeta resultante con `game/` y el lanzador a Ports.
4. Si cancelas con Select + Start, vuelve a abrir el port para aprovechar los pasos terminados. Los siguientes arranques reutilizan la instalación.

| Carpeta original | Ruta que debe existir |
|---|---|
| `Maiden Cops_Data/` completa | `gamedata/Maiden Cops_Data/Managed/Assembly-CSharp.dll` |
| `MonoBleedingEdge/etc/` | `gamedata/MonoBleedingEdge/etc/mono/` |

### Sin conexión

La primera preparación obtiene los componentes oficiales por Internet. Para hacerla sin red, coloca el siguiente instalador en `gamedata/` antes de empezar.

- `UnitySetup-Android-Support-for-Editor-2020.3.48f1.exe`

## Controles

| Control | Acción |
|---|---|
| Cruceta o stick izquierdo | Movimiento y navegación por menús. Las diagonales se normalizan para mantener la velocidad. |
| R3 · pulsar el stick derecho | Mostrar u ocultar los FPS. El contador empieza oculto. |
| Select + Start | Cancelar la preparación o salir de la partida. Guarda antes de salir. |

## Rendimiento

La revisión v2.1 adapta la imagen al panel sin estirarla verticalmente. Convierte las texturas a ASTC 4×4 y prepara el audio de FMOD en Vorbis. La caché de audio permite reutilizar los efectos durante el combate.

La ficha del adaptador recoge estas mediciones en **R36S Max con dArkOS4Clone**. El arranque hasta el título tardó entre 23,7 y 29,1 segundos.

| Escena | FPS medidos |
|---|---|
| Menús y selección de personaje | 59,5–60,0 |
| Sala de entrenamiento | 59,3–60,4 |
| Maiden Main Street · combate de 32 segundos | 55,2–60,1 |

Quedan pendientes la preparación completa desde cero en esta entrega, la R36S estándar y las fases 2 a 4 con sus jefes.

## Ayuda

- **Datos rechazados** · Verifica la versión en `VERSION REQUERIDA.txt` y la estructura de carpetas. Usa la edición 1.2.2 de PC.
- **Error de preparación** · Consulta `reports/instalacion.log` y el espacio libre.
- **Regreso al menú** · Antes de reabrir, guarda `log.txt` y `reports/ports.log` si existen. [Informa del fallo](https://github.com/Riosporteador124/maiden-cops-r36s/issues) con modelo, firmware y pasos para reproducirlo. Omite datos personales y archivos comerciales.
- **Actualización** · Cierra el juego y respalda toda la carpeta `maidencops-pc/saves/`. Conserva esa carpeta al actualizar.

## Código del adaptador

[Lanzador](src/Maiden%20Cops.sh) · [Preparador](src/maidencops-pc/preparar.py) · [Limpieza](src/maidencops-pc/cleanup_sources.py) · [PortCompat](src/maidencops-pc/compat/portcompat.sh)

En [src/](src/) se pueden consultar los scripts y una selección de fuentes. Para jugar descarga el ZIP del adaptador en Releases, que incluye los binarios y las bibliotecas.

## Contribuidores

- **[Dani](https://github.com/Riosporteador124)** · Autor de la adaptación.
- **ChatGPT y Gemini** · Herramientas de IA de apoyo al proyecto PortsDani.

## Licencias

[Avisos originales de terceros](avisos/) · [PortMaster-Unity](avisos/PortMaster-Unity.txt) · [Mono.Cecil](avisos/Mono.Cecil.txt) · [ARM Mali](avisos/libMali.txt) · [Python](avisos/Python.txt)

Cada componente mantiene sus condiciones. El juego, sus recursos y las marcas pertenecen a sus respectivos titulares.