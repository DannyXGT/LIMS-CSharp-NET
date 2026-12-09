# Programación Física: identificación de partes y captura

La identificación se registra por ejecución, con permiso `physical.cut`. En Corte,
seleccionar el ensayo y pulsar **Identificar partes** junto a las estaciones. Cada fila permite
identificación libre, tipo Fabric / Print / Otra parte y descripción. La letra no
determina el tipo: A Fabric, B Fabric y A Print son tres partes independientes.
Otra parte requiere descripción. No se generan combinaciones automáticamente.

En Preparación, **Generar hojas** activa la lectura del sticker.
El editor permite elegir las partes y la cantidad de hojas por parte. Cada hoja
conserva su identificador, parte, método, plantilla, versiones y resultados. Una
parte que ya tiene hojas vinculadas conserva su identidad; otra identificación se
registra como una parte nueva. Las hojas históricas sin parte vinculada permanecen
consultables; no se reclasifican automáticamente.

En Verificación, la captura principal muestra la matriz seco / húmedo. Los datos
adicionales y documentos tienen sus propias pestañas. Las hojas ISO vinculadas a
Fabric o Print mantienen N/A en la otra superficie; el servidor impide mezclar sus
calificaciones. El método se selecciona explícitamente. Una captura con otro método
no se convierte en reporte oficial sin la plantilla aprobada correspondiente.

El lector usa la entrada interna de Report List, sin campo para códigos. Se pausa
con ventanas de trabajo abiertas. Cada JOB y contexto tiene una burbuja que se
actualiza al repetir la lectura; se muestran hasta tres simultáneas. Desaparecen
tras cinco segundos, u ocho para advertencias/errores; el puntero pausa el cierre.
Los filtros tienen acceso directo. Lector, turno, impresión y actualización están
agrupados en Acciones. Los popups usan el tema y los iconos del LIMS. El lector se
pausa mientras hay menús abiertos y se reanuda al cerrarlos. La cabecera y las
pestañas son compactas; la tabla adapta sus columnas al ancho disponible.

## Actualización pendiente del servidor

El cliente y la API están preparados localmente. La nueva identificación requiere
desplegar la API actualizada y aplicar `scripts/physical/20261209_02_specimens.sql`
después de la migración inicial de Físico. El script es aditivo, transaccional y no
se ejecuta al iniciar la aplicación. `GET /api/physical/status` informa
`specimenTrackingReady`. Sin estas tablas permanecen las operaciones anteriores;
el guardado de partes se bloquea con una explicación. El paquete de API incluye
el SQL y las instrucciones, excluyendo configuración y credenciales.

## Evidencia local

[Resultados verificables](evidence/physical-wip/validation.json): 30 pruebas de API,
14 de persistencia en PostgreSQL desechable y 27 de presentación/lector. Catorce
escenarios WinUI en la primera validación. La revisión visual incorpora cinco
escenarios adicionales para menús y pausa del lector (19 en total), capturas de
los popups XAML y comprobación de desbordes. Se comprueban 1366×768 y 1920×1080
con escala 125 %. La evidencia de teclado real se conserva por separado.
Cliente x64 y harness compilados sin advertencias ni errores. El conjunto completo
de escritorio tiene una falla previa ajena a Físico; estas son pruebas dirigidas.

- [Partes A/B y Fabric/Print](evidence/physical-wip/physical-identification.png)
- [Captura por parte](evidence/physical-wip/physical-verify-editor.png)
- [Notificaciones](evidence/physical-wip/physical-toast-bubbles.png)
- [Programación](evidence/physical-wip/physical-general.png)

Las capturas usan HTTP e identidad sintéticos. No se desplegó la API ni se aplicó
SQL en producción. La aceptación con sesión real, lector físico e impresora sigue
pendiente en el entorno de destino.
