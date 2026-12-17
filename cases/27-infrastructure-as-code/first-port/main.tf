# The first port: the wiki page (before/RUNBOOK.md) written as Terraform, one resource per command.
# It applies without an error. tests/contract.py shows what it leaves out.

terraform {
  required_version = ">= 1.11"
  required_providers {
    docker = {
      source  = "kreuzwerker/docker"
      version = "4.7.0"
    }
  }
}

variable "app_image" { default = "shop-orders:1.4.2" }
variable "port" { default = 8080 }
variable "db_port" { default = 5432 }
variable "super_password" { sensitive = true }
variable "app_password" { sensitive = true }
variable "report_password" { sensitive = true }

provider "docker" {}

# 1
resource "docker_network" "shop" {
  name = "shop"
}

resource "docker_volume" "pgdata" {
  name = "shop-pgdata"
}

# 2
resource "docker_image" "postgres" {
  name         = "postgres:17"
  keep_locally = true
}

resource "docker_container" "db" {
  name  = "shop-db"
  image = docker_image.postgres.image_id
  env   = ["POSTGRES_PASSWORD=${var.super_password}"]

  networks_advanced {
    name = docker_network.shop.name
  }
  ports {
    internal = 5432
    external = var.db_port
  }
  volumes {
    volume_name    = docker_volume.pgdata.name
    container_path = "/var/lib/postgresql/data"
  }

  # 3 and 5
  upload {
    file = "/docker-entrypoint-initdb.d/init.sql"
    content = replace(replace(file("${path.module}/init.sql"),
      "APP_PASSWORD", var.app_password),
    "REPORT_PASSWORD", var.report_password)
  }
}

# 4
resource "docker_container" "app" {
  name  = "shop-app"
  image = var.app_image
  env = [
    "DB_HOST=${docker_container.db.name}",
    "DB_PASSWORD=${var.app_password}",
  ]

  networks_advanced {
    name = docker_network.shop.name
  }
}

# 6
resource "docker_image" "nginx" {
  name         = "nginx:1.29"
  keep_locally = true
}

resource "docker_container" "proxy" {
  name  = "shop-proxy"
  image = docker_image.nginx.image_id

  networks_advanced {
    name = docker_network.shop.name
  }
  ports {
    internal = 80
    external = var.port
  }
  upload {
    file    = "/etc/nginx/conf.d/default.conf"
    content = file("${path.module}/nginx.conf")
  }

  depends_on = [docker_container.app]
}
