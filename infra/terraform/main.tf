# Aşama 4a: yerel Kubernetes cluster'ı (kind) + DTAP ortamları için namespace'ler.
# Dev = docker compose (yerinde kalıyor). Test / Acceptance / Prod = bu cluster'daki namespace'ler.

# --- 1. Cluster: Docker içinde tek konteynerlik bir Kubernetes "node"u ---
resource "kind_cluster" "rezervops" {
  name = "rezervops" # kubectl context adı: kind-rezervops

  # Node imajı = Kubernetes sürümü. Digest'e sabit (Aşama 3d kuralı); v1.36 = kubectl 1.36 ile aynı minor.
  # Değer kind 0.33.0 sürüm notlarından.
  node_image = "kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"

  wait_for_ready = true # apply, control plane hazır olunca biter (namespace'ler hemen oluşturulabilsin)

  kind_config {
    kind        = "Cluster"
    api_version = "kind.x-k8s.io/v1alpha4"

    node {
      role = "control-plane" # tek node: hem yönetim hem iş yükü (RAM için yeterli)

      # Aşama 4b'deki ingress-nginx sadece bu etiketli node'a kurulur (kind'ın ingress rehberi)
      kubeadm_config_patches = [
        "kind: InitConfiguration\nnodeRegistration:\n  kubeletExtraArgs:\n    node-labels: \"ingress-ready=true\"\n"
      ]

      # compose'daki "127.0.0.1:<host>:<konteyner>" kalıbıyla aynı fikir: host portu → node konteynerinin portu.
      # Şimdilik boşta; 4b'de ingress bu portlardan dışarı açılacak. Sadece bu makineden erişilir.
      extra_port_mappings {
        container_port = 80
        host_port      = 80
        listen_address = "127.0.0.1"
      }
      extra_port_mappings {
        container_port = 443
        host_port      = 443
        listen_address = "127.0.0.1"
      }
    }
  }
}

# --- 2. kubernetes provider'ı: yukarıdaki cluster'a bağlanır ---
# Bağlantı bilgileri cluster'ın çıktılarından gelir (kubeconfig dosyasına bakmaz).
# Bu sertifikalar state'e de yazılır: state'in repoya girmemesinin sebebi bu.
provider "kubernetes" {
  host                   = kind_cluster.rezervops.endpoint
  client_certificate     = kind_cluster.rezervops.client_certificate
  client_key             = kind_cluster.rezervops.client_key
  cluster_ca_certificate = kind_cluster.rezervops.cluster_ca_certificate
}

# --- 3. Ortam namespace'leri: aynı cluster'da üç ayrı "oda" ---
# for_each: listedeki her ad için bir kaynak. Adresleri: kubernetes_namespace_v1.env["test"] vb.
resource "kubernetes_namespace_v1" "env" {
  for_each = toset(["test", "acceptance", "prod"])

  metadata {
    name = each.key
  }
}
