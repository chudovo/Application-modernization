# The containers. Every setting that came from an incident carries the incident in a comment,
# because the next person will ask why it is there before deleting it.

resource "docker_network" "shop" {
  name = var.name
}

resource "docker_volume" "pgdata" {
  name = "${var.name}-pgdata"

  lifecycle {
    # The orders live here. No plan that deletes this volume can be applied.
    prevent_destroy = true
  }
}

resource "docker_image" "postgres" {
  name         = "postgres:17"
  keep_locally = true
}

resource "docker_image" "nginx" {
  name         = "nginx:1.29"
  keep_locally = true
}

resource "docker_container" "db" {
  name    = "${var.name}-db"
  image   = docker_image.postgres.image_id
  restart = "unless-stopped" # 2022-09
  env     = ["POSTGRES_PASSWORD_FILE=/run/secrets/postgres"]

  # 2025-10: the daily report cut the day in UTC. On the old server this is a setting of the
  # database, stored in the volume; here it is a setting of the server, visible in this file.
  command = ["postgres", "-c", "timezone=${var.timezone}"]

  log_driver = "json-file"
  log_opts   = local.log_opts

  networks_advanced {
    name = docker_network.shop.name
  }
  ports {
    internal = 5432
    external = var.db_port
    ip       = "127.0.0.1" # 2024-02, audit: not reachable from the office network
  }
  volumes {
    volume_name    = docker_volume.pgdata.name
    container_path = "/var/lib/postgresql/data"
  }
  volumes {
    host_path      = "${var.secrets_dir}/postgres"
    container_path = "/run/secrets/postgres"
    read_only      = true
  }

  # Terraform waits until PostgreSQL answers before it creates roles in it.
  healthcheck {
    test         = ["CMD", "pg_isready", "-q", "-h", "127.0.0.1", "-U", "postgres"]
    interval     = "2s"
    timeout      = "2s"
    retries      = 30
    start_period = "5s"
  }
  wait         = true
  wait_timeout = 120
}

resource "docker_container" "app" {
  name    = "${var.name}-app"
  image   = var.app_image
  restart = "unless-stopped" # 2022-09: died at night, stayed down until the morning
  env = [
    "DB_HOST=${docker_container.db.name}",
    "DB_PASSWORD_FILE=/run/secrets/shop_app",
  ]

  memory      = 256 # 2025-05: the kernel killed PostgreSQL to make room for this process
  memory_swap = 256

  log_driver = "json-file"
  log_opts   = local.log_opts

  networks_advanced {
    name = docker_network.shop.name
  }
  volumes {
    host_path      = "${var.secrets_dir}/shop_app"
    container_path = "/run/secrets/shop_app"
    read_only      = true
  }

  # The application creates its tables as shop_app in the database shop: both must exist first.
  depends_on = [postgresql_database.shop, postgresql_extension.pg_trgm, postgresql_default_privileges.report_reads_new_tables]
}

resource "docker_container" "proxy" {
  name    = "${var.name}-proxy"
  image   = docker_image.nginx.image_id
  restart = "unless-stopped"

  log_driver = "json-file"
  log_opts   = local.log_opts

  networks_advanced {
    name = docker_network.shop.name
  }
  ports {
    internal = 80
    external = var.port
  }
  upload {
    file = "/etc/nginx/conf.d/default.conf"
    content = templatefile("${path.module}/nginx.conf.tftpl", {
      upstream = docker_container.app.name
    })
  }
}
