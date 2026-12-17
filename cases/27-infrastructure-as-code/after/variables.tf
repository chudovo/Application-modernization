variable "name" {
  description = "Name of the environment. Every container, the network and the volume carry it."
  type        = string
  default     = "shop"
}

variable "app_image" {
  description = "Image of the order service."
  type        = string
  default     = "shop-orders:1.4.2"
}

variable "port" {
  description = "Port of the proxy on the host."
  type        = number
  default     = 8080
}

variable "db_port" {
  description = "Port of PostgreSQL on the loopback address of the host."
  type        = number
  default     = 5432
}

variable "secrets_dir" {
  description = "Absolute path of a directory with three files: postgres, shop_app, shop_report. One password in each."
  type        = string
}

variable "timezone" {
  description = "The reports cut the day in this time zone."
  type        = string
  default     = "Europe/Berlin"
}

locals {
  # 2023-01, disk full. Every container gets the limit, not only the one that filled the disk that day.
  log_opts = {
    "max-size" = "10m"
    "max-file" = "3"
  }
}
