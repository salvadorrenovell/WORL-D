# WORL-D

Editor de manuscritos y organizador de novelas y sagas para Windows. WORL-D guarda los proyectos en el equipo y funciona sin conexión.

## Descargar e instalar

Abre la sección **Releases** y descarga el ZIP para Windows x64. Extrae su contenido y ejecuta `WORL-D-Instalar.exe`. Se requiere .NET Framework 4.8. El manual en castellano está disponible junto a la descarga. El instalador carece de firma pública.

## Escritura y publicación

- Biblioteca local de novelas y sagas con búsqueda, favoritos y orden de volúmenes.
- Manuscrito paginado con estilos, tablas, revisión y un editor de márgenes, encabezados, pies y numeración.
- Universo con fichas personalizables, cronología, mapas de relaciones y corcho visual.
- Compilación a DOCX, PDF vectorial, EPUB, EPUB para Kindle y FDX para Final Draft.

## Código y compilación

El código está en `fuente/src`. Las pruebas están en `fuente/tests`.

Para generar el editor x64, ejecuta `fuente/tools/compilar-net48.py --help` y proporciona el host .NET, el compilador Roslyn y las referencias de .NET Framework 4.8. En GNU/Linux, `fuente/tools/build.py --managed-exe RUTA_DEL_EDITOR` empaqueta el binario en `fuente/dist/WORL-D-Instalar-Precompilado.exe`.

## Licencia

WORL-D se distribuye bajo la [licencia MIT](LICENSE).
