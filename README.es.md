**Español** · [English](README.md)

![WORL-D · Un manuscrito. Todo un universo.](docs/readme/cover-es.svg)

**WORL-D es un editor gratuito y de código abierto para escribir novelas y sagas en Windows.** Trabaja sin conexión, abre dos volúmenes en paralelo y consulta los personajes, lugares y sucesos que comparten sin salir del manuscrito.

**[Descargar WORL-D 1.3.9 para Windows x64 ↓](https://github.com/salvadorrenovell/WORL-D/raw/main/downloads/WORL-D_1.3.9_Windows_x64.zip)** · [Manual en castellano](manuals/WORL-D_es.pdf) · [Novedades](NOVEDADES-CHANGES.txt)

[![Manuscrito de La primera ciudad con el índice de capítulos a la izquierda, dos volúmenes en la parte superior y el inspector a la derecha](docs/readme/manuscript.png)](docs/readme/manuscript.png)

*El archipiélago · Captura de prueba de WORL-D 1.3.9 en castellano. Pulsa la imagen para ampliarla. Los proyectos nuevos empiezan en blanco.*

## Instalar o actualizar

Necesitas **Windows x64 y .NET Framework 4.8**. El ZIP incluye el programa compilado, los manuales y el código fuente.

1. Si ya usas WORL-D, guarda una copia de tus proyectos y cierra el programa.
2. Descarga el [ZIP para Windows](https://github.com/salvadorrenovell/WORL-D/raw/main/downloads/WORL-D_1.3.9_Windows_x64.zip) y elige **Extraer todo** en una carpeta nueva. El botón verde de GitHub descarga el repositorio completo.
3. Ejecuta `WORL-D-Instalar.exe`, elige el idioma y comprueba la versión de destino. El asistente detecta instalaciones en la ubicación habitual de tu cuenta y ofrece instalar, actualizar o reinstalar.
4. Abre WORL-D desde Inicio. En **Biblioteca**, elige **Nueva novela** o **Nueva saga** y guarda tu archivo `.world`.

> [!IMPORTANT]
> El instalador carece de firma digital pública. Consulta el [SHA-256 del ZIP](downloads/WORL-D_1.3.9_SHA256.txt) para comprobar la integridad de la descarga. El ejecutable probado conserva el identificador interno `1.3.9-preview.10`. Puedes comprobar si coincide con el paquete ejecutando `Comprobar_version.cmd`.

## ¿Quién apagó el faro?

En el primer volumen, Elena ve apagarse el faro a medianoche. En el segundo, un testigo asegura que ya estaba apagado a las once. ¿Es una pista o un despiste? Así puedes seguir el hilo en WORL-D.

1. **Recupera la escena.** Pulsa **Ctrl+J** y combina palabras del volumen, acto, título o sinopsis. Lee el fragmento antes de saltar de capítulo. Si recuerdas una frase literal, usa **Buscar en novela**.
2. **Contrasta las dos versiones.** Abre el otro volumen en una segunda ventana. Cada libro tiene su propio manuscrito. Los volúmenes de una saga comparten fichas, tipos y eventos en un único archivo `.world`.
3. **Registra los hechos.** Crea una ficha para el faro y enlázala con Elena y el testigo. En **Tipos** puedes diseñar una ficha de testimonio con campos para la fuente, la hora declarada y el grado de certeza.
4. **Ordena las pistas.** En el **Corcho**, mueve tarjetas, cambia el color de los conectores y guarda la vista. En **Cronología**, registra los sucesos y define qué debe ocurrir primero. Las comprobaciones de continuidad se basan en los datos y las reglas que introduces. Tú decides si el testigo miente.

## Del borrador a la edición

| Tarea | Herramientas |
| --- | --- |
| Escribir | Páginas con reglas, estilos, tablas, ilustraciones y notas al pie. El inspector mantiene a la vista la sinopsis y el objetivo de palabras. |
| Trabajar por escenas | Abre el **Taller narrativo** con **Ctrl+Mayús+T**. Compara escenas en pestañas y consulta fuentes junto al texto. |
| Revisar | Comprueba la ortografía con **F7**, añade comentarios, compara versiones y revisa cambios importados de Word. |
| Importar un borrador | Importa Markdown o DOCX. Para Scrivener, conserva la carpeta completa y selecciona el archivo `.scrivx` en el Taller. |
| Preparar el libro | Elige capítulos, tamaño de página, márgenes interiores, cabeceras, pies y numeración. Revisa la portada y el índice antes de exportar. |

**Formatos de salida** · DOCX para trabajar con un editor, PDF vectorial para maquetación fija, EPUB para lectura adaptable y FDX para guiones de Final Draft. La opción Kindle genera un EPUB.

**Consejo** · Pulsa **Ctrl+K** para buscar una acción y **Ctrl+F1** para plegar la cinta. Usa **Ctrl+Mayús+S** para guardar una copia con otro nombre. Incluye también los materiales externos en tus copias de seguridad.

## Manuales en ocho idiomas

[Español](manuals/WORL-D_es.pdf) · [English](manuals/WORL-D_en.pdf) · [Français](manuals/WORL-D_fr.pdf) · [Italiano](manuals/WORL-D_it.pdf) · [हिन्दी](manuals/WORL-D_hi.pdf) · [日本語](manuals/WORL-D_ja.pdf) · [简体中文](manuals/WORL-D_zh-Hans.pdf) · [繁體中文](manuals/WORL-D_zh-Hant.pdf)

El ZIP incluye estas guías en la carpeta `manuals`. También puedes consultar los manuales extensos en [castellano](WORL-D_Manual_de_uso.pdf) e [inglés](WORL-D_User_Manual_EN.pdf).

## Comunidad y desarrollo

[Comunicar un problema](https://github.com/salvadorrenovell/WORL-D/issues/new) · [Código](fuente/src) · [Pruebas](fuente/tests) · [Compilación](COMPILAR.txt) · [Build guide](BUILD-EN.md)

Para informar de un fallo, indica tu versión de Windows, la escala de pantalla, los pasos y el resultado esperado. Si necesitas mostrar un ejemplo, utiliza texto ficticio y oculta los datos personales.

Desde la versión 1.2.0, WORL-D se distribuye bajo [GPL-3.0-only](LICENSE). Las versiones publicadas anteriormente bajo MIT conservan sus [condiciones originales](NOTICE-MIT.txt).
