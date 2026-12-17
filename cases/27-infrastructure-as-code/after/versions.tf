terraform {
  required_version = ">= 1.11" # write-only attributes: the passwords of the roles never reach the state

  required_providers {
    docker = {
      source  = "kreuzwerker/docker"
      version = "4.7.0"
    }
    postgresql = {
      source  = "cyrilgdn/postgresql"
      version = "1.27.0"
    }
  }
}

provider "docker" {}

# Terraform reaches PostgreSQL the way the administrator does: on the loopback address of the host.
# The password is read from a file when a plan is made and is not written anywhere.
provider "postgresql" {
  host      = "127.0.0.1"
  port      = var.db_port
  username  = "postgres"
  password  = trimspace(file("${var.secrets_dir}/postgres"))
  sslmode   = "disable"
  superuser = true
}
