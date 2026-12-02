# Endevour FaceIt Web

PWA con Blazor, ASP.NET Core, PostgreSQL y Redis. La marcación y el reconocimiento facial requieren conexión con el servidor. La PWA muestra un aviso si se pierde la conexión y evita guardar pantallas privadas en la caché del navegador.

- El administrador de plataforma crea, suspende y habilita negocios. Cada administrador de negocio gestiona su personal, configuración, Gantt y reportes PDF y CSV.
- Los empleados marcan entrada y salida por contraseña o comparación facial con su cuenta. Se puede elegir otra cámara cuando el navegador expone varias.
- Redis guarda temporalmente el resumen diario y limita los intentos de autenticación y marcación. PostgreSQL conserva los registros. La aplicación autoriza cada operación por negocio y una relación compuesta impide asociar marcaciones con cuentas de otro negocio.
- YuNet y SFace se ejecutan con CPU. El anillo de claves de ASP.NET Core Data Protection protege las plantillas. Las capturas recibidas se procesan en memoria. El reconocimiento carece de detección de vida.
- La versión de la aplicación está en `FaceIt.Web.csproj` y se consulta en `/api/v1/version`. Las migraciones de PostgreSQL están en `src/FaceIt.Web/Data/Migrations`.

## Despliegue en Ubuntu

El stack usa Docker Compose, Nginx Proxy Manager y Cloudflare Tunnel, con la red externa `proxy` de AegiTasks y AegiFitness. El contenedor de aplicación y los modelos se publican para Linux amd64.

Desde la raíz del proyecto:

~~~bash
cp .env.web.example .env.web
chmod 600 .env.web
docker network inspect proxy
~~~

Configura el hostname público en `FACEIT_HOST`. Usa `openssl rand -hex 32` para generar un valor distinto para cada uno de estos secretos: `FACEIT_POSTGRES_PASSWORD`, `FACEIT_REDIS_PASSWORD` y `FACEIT_BOOTSTRAP_PASSWORD`.

~~~bash
docker compose --env-file .env.web -f compose.web.yaml up --build -d
docker compose --env-file .env.web -f compose.web.yaml ps -a
docker compose --env-file .env.web -f compose.web.yaml logs migrate
~~~

El servicio `migrate` aplica las migraciones de EF Core y crea el administrador inicial cuando la plataforma está vacía. Es normal que termine como `Exited (0)`. Para iniciar sesión usa el código de negocio `plataforma` y el usuario `FACEIT_BOOTSTRAP_USER`, por defecto `admin`. Cambia su contraseña en **Mi cuenta**. Los administradores usan contraseñas de al menos 12 caracteres y los empleados de al menos 8.

### Nginx Proxy Manager y Cloudflare

1. Agrega un Proxy Host para `FACEIT_HOST` en Nginx Proxy Manager. Selecciona el esquema `http`, el hostname `faceit-web` y el puerto `80`. En **Advanced**, configura `proxy_request_buffering off;` para transmitir las capturas al servicio.
2. Agrega un hostname público al túnel existente y apunta el origen a Nginx Proxy Manager, por ejemplo `http://npm:80` si ese es su nombre actual. En un túnel configurado por archivo, coloca el hostname antes de la regla final `http_status:404`.
3. Publica el hostname con HTTPS a través del túnel, sin un acceso público directo al origen, y usa una regla de Cloudflare que omita la caché para ese hostname. Conserva la cabecera `CF-Connecting-IP` para que el límite de intentos se aplique a la dirección del visitante. El Nginx del stack comunica el protocolo HTTPS externo a la aplicación. [Cabeceras de Cloudflare](https://developers.cloudflare.com/fundamentals/reference/http-headers/)
4. Comprueba `https://TU_HOST/health/ready` y `https://TU_HOST/api/v1/version`. Inicia sesión, crea un negocio y prueba la cámara en los equipos de las estaciones.

La red privada usa `10.217.71.0/24`. Si esa subred ya está ocupada, configura `FACEIT_PRIVATE_SUBNET` con una subred libre. PostgreSQL, Redis y Kestrel se enlazan por la red privada de Docker.

### Actualizaciones y respaldo

Conserva los volúmenes `postgres`, `redis` y `keys`. Respalda PostgreSQL y `keys` juntos. Las claves permiten leer las plantillas faciales y requieren el mismo control de acceso que el respaldo. Actualiza `FACEIT_VERSION` junto con `FaceIt.Web.csproj` al crear una versión nueva. El servicio de migraciones aplica los cambios pendientes durante la actualización.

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
