
resource "azurerm_user_assigned_identity" "github_actions" {
  name                = "id-${local.base_name}-github-actions"
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name

  tags = local.tags
}

resource "azurerm_federated_identity_credential" "github_actions" {
  name                = "fic-${local.base_name}-github-actions"
  resource_group_name = azurerm_resource_group.main.name
  parent_id           = azurerm_user_assigned_identity.github_actions.id

  issuer   = "https://token.actions.githubusercontent.com"
  subject  = "repo:techZone19@192142188/cloud-incident-management@1466475390:environment:azure-deploy"
  audience = ["api://AzureADTokenExchange"]
}

# Allows GitHub Actions to push application images to ACR.
resource "azurerm_role_assignment" "github_actions_acr_push" {
  scope                = azurerm_container_registry.main.id
  role_definition_name = "AcrPush"
  principal_id         = azurerm_user_assigned_identity.github_actions.principal_id
}

# Allows GitHub Actions to read ACR metadata.
resource "azurerm_role_assignment" "github_actions_acr_reader" {
  scope                = azurerm_container_registry.main.id
  role_definition_name = "Reader"
  principal_id         = azurerm_user_assigned_identity.github_actions.principal_id
}

# Allows GitHub Actions to retrieve non-admin AKS credentials.
resource "azurerm_role_assignment" "github_actions_aks_cluster_user" {
  scope                = azurerm_kubernetes_cluster.main.id
  role_definition_name = "Azure Kubernetes Service Cluster User Role"
  principal_id         = azurerm_user_assigned_identity.github_actions.principal_id
}

# Allows deployment management within the application namespace.
resource "azurerm_role_assignment" "github_actions_aks_namespace_writer" {
  scope = "${azurerm_kubernetes_cluster.main.id}/namespaces/incident-platform"

  role_definition_name = "Azure Kubernetes Service RBAC Writer"
  principal_id         = azurerm_user_assigned_identity.github_actions.principal_id
}

resource "azurerm_role_assignment" "github_actions_aks_namespace_contributor" {
  scope                = azurerm_kubernetes_cluster.main.id
  role_definition_name = "Azure Kubernetes Service Namespace Contributor"
  principal_id         = azurerm_user_assigned_identity.github_actions.principal_id
}
