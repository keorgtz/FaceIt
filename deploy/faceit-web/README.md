# Endevour FaceIt Web

PWA con Blazor, ASP.NET Core, PostgreSQL y Redis. La marcación y el reconocimiento facial requieren conexión con el servidor. La PWA muestra un aviso si se pierde la conexión y evita guardar pantallas privadas en la caché del navegador.

- El **Administrador Total** entra a `/administrador` con su usuario y contraseña. Desde **Negocios** registra el nombre único de vinculación, **NegocioPass** y la vigencia, además de gestionar el personal. FaceIt asigna el **NegocioId** al guardar en formato `KS-XXXXXXXX`. Los negocios existentes conservan su código. Los negocios suspendidos, vencidos o pendientes de vigencia no tienen acceso.
- En el dispositivo, elige **Dar de alta un negocio en este dispositivo** e ingresa el nombre único, **NegocioId** y **NegocioPass**. En el reloj los empleados se identifican con su cuenta y contraseña o rostro. La cámara busca el rostro entre los usuarios activos del negocio vinculado.
- El **Gerente** abre **Panel del negocio** desde el reloj y se identifica con su usuario y contraseña. Usa **Bloquear panel** para volver al reloj. **Desvincular dispositivo** cierra también la sesión del reloj. En **Negocios → Vinculación** el Administrador Total puede cambiar la clave o el nombre único para exigir una nueva vinculación en los relojes.
- Los negocios, las cuentas y las marcaciones guardan el identificador de quien dio de alta o modificó el registro y las fechas en UTC. La migración recupera la fecha y el usuario de alta de las marcaciones históricas a partir de su hora y cuenta. Las altas antiguas de negocios y cuentas quedan sin atribución cuando el dato histórico no existe.
- Redis guarda temporalmente el resumen diario y limita los intentos de autenticación y marcación. PostgreSQL conserva los registros. La aplicación autoriza cada operación por negocio y una relación compuesta impide asociar marcaciones con cuentas de otro negocio.
- YuNet y SFace se ejecutan con CPU. El anillo de claves de ASP.NET Core Data Protection protege las plantillas. Las capturas recibidas se procesan en memoria. El reconocimiento carece de detección de vida.
- La versión de la aplicación está en `FaceIt.Web.csproj` y se consulta en `/api/v1/version`. Las migraciones de PostgreSQL están en `src/FaceIt.Web/Data/Migrations`.

## Despliegue en Ubuntu

El stack usa Docker Compose 2.20 o posterior, Nginx Proxy Manager y Cloudflare Tunnel, con la red externa `proxy` de AegiTasks y AegiFitness. El contenedor de aplicación y los modelos se publican para Linux amd64. Compose lee `.env.web` automáticamente desde la raíz del proyecto.

Desde la raíz del proyecto:

~~~bash
cp .env.web.example .env.web
chmod 600 .env.web
docker network inspect proxy
~~~

Configura el hostname público en `FACEIT_HOST`. Usa `openssl rand -hex 32` para generar un valor distinto para cada uno de estos secretos: `FACEIT_POSTGRES_PASSWORD`, `FACEIT_REDIS_PASSWORD` y `FACEIT_BOOTSTRAP_PASSWORD`.

~~~bash
docker compose up -d --build
docker compose ps -a
docker compose logs migrate
~~~

El servicio `migrate` aplica las migraciones de EF Core y crea el Administrador Total cuando la plataforma está vacía. Es normal que termine como `Exited (0)`. Inicia sesión como **Administrador Total** con `FACEIT_BOOTSTRAP_USER`, por defecto `admin`. Cambia su contraseña en **Mi cuenta**. Las contraseñas aceptan desde cuatro caracteres, incluidas las de cuatro dígitos.

### Nginx Proxy Manager y Cloudflare

1. Agrega un Proxy Host para `FACEIT_HOST` en Nginx Proxy Manager. Selecciona el esquema `http`, el hostname `faceit-web` y el puerto `80`. En **Advanced**, configura `proxy_request_buffering off;` para transmitir las capturas al servicio.
2. Agrega un hostname público al túnel existente y apunta el origen a Nginx Proxy Manager, por ejemplo `http://npm:80` si ese es su nombre actual. En un túnel configurado por archivo, coloca el hostname antes de la regla final `http_status:404`.
3. Publica el hostname con HTTPS a través del túnel, sin un acceso público directo al origen, y usa una regla de Cloudflare que omita la caché para ese hostname. Conserva la cabecera `CF-Connecting-IP` para que el límite de intentos se aplique a la dirección del visitante. El Nginx del stack comunica el protocolo HTTPS externo a la aplicación. [Cabeceras de Cloudflare](https://developers.cloudflare.com/fundamentals/reference/http-headers/)
4. Comprueba `https://TU_HOST/health/ready` y `https://TU_HOST/api/v1/version`. Inicia sesión, crea un negocio y prueba la cámara en los equipos de las estaciones.

La red privada usa `10.217.71.0/24`. Si esa subred ya está ocupada, configura `FACEIT_PRIVATE_SUBNET` con una subred libre. PostgreSQL, Redis y Kestrel se enlazan por la red privada de Docker.

### Actualizaciones y respaldo

Actualiza el código en el mismo directorio y ejecuta `docker compose up -d --build` con tu `.env.web` existente. Compose conserva el proyecto `faceit-web` y sus volúmenes. El servicio `migrate` aplica las migraciones pendientes antes de iniciar la aplicación. Si vienes de la versión 0.1, asigna vigencia a los negocios existentes antes de volver a vincular sus dispositivos.

Al actualizar a la versión 0.3, los administradores de negocio conservan sus cuentas como **Gerentes**. Entra como **Administrador Total**, abre **Negocios → Vinculación** y asigna un nombre único y un **NegocioPass** a cada negocio existente. El **NegocioId** es el código que ya usaba ese negocio. Con estos datos, vuelve a vincular sus dispositivos.

Los dispositivos comprueban la versión al abrir FaceIt, volver a la ventana o recuperar la conexión. Las ventanas activas también comprueban si hay cambios cada minuto. La PWA descarta sus cachés anteriores y recarga la pantalla cuando está libre. Si hay un formulario editado, la actualización visual se aplica al navegar o guardar. Conserva la regla de Cloudflare que omite la caché para el dominio.

Respalda PostgreSQL y el volumen `keys` juntos. Las claves permiten leer las plantillas faciales y requieren el mismo control de acceso que el respaldo.

~~~bash
dotnet tool restore
dotnet ef migrations add NombreDelCambio --project src/FaceIt.Web --output-dir Data/Migrations
dotnet ef migrations has-pending-model-changes --project src/FaceIt.Web
~~~

## Desarrollo local

Proporciona `ConnectionStrings__FaceIt`, `ConnectionStrings__Redis`, `Bootstrap__Password` y `Database__MigrateOnStartup=true`. En Windows, `scripts/Get-FaceModels.ps1` descarga los modelos. Configura `Recognition__ModelsPath` con la ruta absoluta a `src/FaceIt.Wpf/Models`. El Dockerfile descarga y verifica las mismas revisiones al construir la imagen.

~~~bash
dotnet run --project src/FaceIt.Web
~~~

Abre la URL local que indica ASP.NET Core. Para probar la cámara en desarrollo, usa el origen `localhost`.
