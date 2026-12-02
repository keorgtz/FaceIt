# Endevour FaceIt

La [versión web](deploy/faceit-web/README.md) incluye PostgreSQL, Redis, administración de negocios y una PWA para marcar por cámara o contraseña. El stack usa Docker Compose y la red `proxy` de Nginx Proxy Manager.

Reloj checador local para Windows x64 creado por Kevin Ortiz en KeorSoft. La interfaz WPF usa Material Design 3 con MaterialDesignInXaml 5.2.1 y la paleta SHEBlue de Endevour en modo claro y oscuro.

## Compilar y abrir

Ejecuta `Release.bat` con el SDK de .NET 10 x64 instalado para compilar y abrir Endevour FaceIt. La primera compilación descarga las dependencias y los modelos de OpenCV Zoo, que el script verifica con SHA-256. Para usar la estación, copia únicamente `artifacts\Release\EndevourFaceIt.exe` a un equipo Windows x64 y ábrelo. El archivo incluye .NET, los modelos y las dependencias nativas. Windows extrae los archivos de ejecución a su caché local la primera vez.

El script empaqueta las bibliotecas de Visual C++ cuando encuentra los redistribuibles x64 en Visual Studio o Build Tools. Si al compilar advierte que no las encontró, instala el [Microsoft Visual C++ Redistributable v14 x64](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/) en la estación que usará el reconocimiento. Cierra Endevour FaceIt antes de regenerar el ejecutable.

## Activar la licencia

Al abrir Endevour FaceIt por primera vez aparece el código de instalación de esa estación. En el [licenciador web de Endevour](https://licencias.endevour.mx/), emite una licencia para ese código desde **Clientes → Licencias → Nueva**. Escribe el identificador de la empresa en Endevour FaceIt y pulsa **Consultar y activar**. El operador aprovisiona la credencial de integración en la estación, en **Credencial de integración** o mediante `FACEIT_LICENSE_API_KEY` para la primera activación. El ejecutable se distribuye sin la credencial.

Endevour FaceIt usa la misma API del PMS, `https://api.endevour.mx`, con un código de instalación propio. Windows protege la licencia y la credencial en la cuenta que las configuró. Una licencia confirmada puede seguir funcionando si la API queda temporalmente inaccesible, hasta su vencimiento. Endevour FaceIt comprueba el estado al iniciar y durante el uso. Una licencia vencida, revocada o correspondiente a otro código bloquea el reloj checador.

Si la licencia vence o es revocada, Endevour FaceIt muestra un aviso con el motivo y el código de instalación para soporte técnico. Cuando soporte confirme la reactivación, selecciona **Consultar y activar** para reanudar el uso desde el mismo aviso. **Cerrar** sale de Endevour FaceIt. Para renovar una licencia vigente, usa **Administración → Licencia**.

## Usar la estación

1. Crea la primera cuenta administradora al abrir Endevour FaceIt. En **Administración → Usuarios**, crea los empleados y asigna una contraseña a cada uno.
2. En **Administración → Configuración → Webcam**, selecciona la cámara por nombre. Usa **Actualizar lista** si acabas de conectarla y **Probar webcam** para confirmar la elección antes de guardar. Después, en **Usuarios**, elige un empleado activo y pulsa **Registrar rostro**. Haz la captura con el empleado frente a la cámara. También puedes ajustar la similitud mínima. El reconocimiento arranca con CPU. Si eliges GPU, DirectML acelera el cálculo de la plantilla facial y Endevour FaceIt vuelve a CPU cuando la GPU no está disponible. La detección de caras sigue usando CPU.
3. Pulsa **Marcar entrada** o **Marcar salida** y confirma con usuario y contraseña o con una captura facial. Cada salida cierra una entrada abierta, incluso si el turno cruza medianoche. Acceder a Administración no genera un registro. Consulta los movimientos recientes en **Administración → Registros**.

Los nombres de usuario y las contraseñas admiten desde 2 caracteres. En **Administración → Reportes**, combina un día o rango de fechas, un usuario y el tipo de movimiento. Usa la misma fecha en **Desde** y **Hasta** para un solo día. Los campos de fecha vacíos dejan ese límite abierto. Revisa el resultado con **Aplicar filtros** y usa **Exportar PDF** o **Exportar CSV** para guardar todos los registros de la consulta.

En **Administración → Línea de tiempo**, el Gantt abre con todos los empleados. Usa el filtro **Empleado** para ver una sola persona y el selector de fecha para recorrer semanas de lunes a domingo, 15 días o meses completos. Selecciona una barra para ver las horas de entrada y salida de la persona en ese día. Los turnos nocturnos se distribuyen entre los días correspondientes. Las entradas pendientes de salida se muestran en amarillo. El total suma los intervalos cerrados de las personas visibles.

Windows puede requerir que habilites el acceso a la cámara para aplicaciones de escritorio. La opción **Automática** usa la primera cámara del controlador. Si desconectas una webcam elegida por nombre, vuelve a conectarla o elige otra para usar el reconocimiento. El reconocimiento de esta versión carece de detección de vida. Puedes deshabilitarlo en Configuración y seguir usando contraseñas.

## Datos y estructura

SQLite se guarda en `%LOCALAPPDATA%\FaceIt\faceit.db`. Las migraciones de EF Core se aplican al iniciar y las horas se guardan en UTC. Las contraseñas se guardan como hashes PBKDF2 con sal. Las capturas se procesan en memoria y solo se guarda la plantilla facial, protegida con DPAPI de la cuenta de Windows. Al mover la base a otro equipo o cuenta de Windows, vuelve a registrar los rostros. La aplicación conserva el historial al desactivar usuarios.

- `FaceIt.Domain` contiene entidades y reglas de asistencia.
- `FaceIt.Application` contiene los casos de uso, interfaces y DTO.
- `FaceIt.Infrastructure` contiene SQLite, las migraciones, las credenciales y el procesamiento facial.
- `FaceIt.MeridianScheduler` incluye el control Gantt de `SHEMeridianUI` de KeorSoft con su plantilla WPF, los recursos SHEBlue de FaceIt y soporte para periodos de 15 días.
- `FaceIt.Wpf` contiene la interfaz, el tema y la composición de dependencias.
