# Aşama 4a: Terraform ve provider sürümleri.
# Tam sabit (">=" ya da "~>" yok): Taha'da ve ileride CI'da aynı sürüm çalışsın.
# Hangi dosyanın indirildiğini .terraform.lock.hcl'deki hash'ler kilitler (commit'lenir).

terraform {
  required_version = "1.17.3"

  required_providers {
    # kind cluster'ını oluşturan provider (kind CLI'ı değil, kind'ın Go kütüphanesini kullanır)
    kind = {
      source  = "tehcyx/kind"
      version = "0.13.0"
    }
    # Cluster'ın İÇİNDEKİ nesneleri (namespace) oluşturan resmi provider
    kubernetes = {
      source  = "hashicorp/kubernetes"
      version = "3.6.0"
    }
  }
}
