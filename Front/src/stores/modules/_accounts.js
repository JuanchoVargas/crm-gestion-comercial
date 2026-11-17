import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";
import { dxLoad } from "@/utils/dx";

export const useAccountStore = defineStore("account", () => {
  const accounts = ref([]);
  const loading = ref(false);
  const error = ref(null);

  const fetchAccounts = async (params = {}) => {
    loading.value = true;
    error.value = null;
    try {
      const qs = params.activeOnly ? "?activeOnly=true" : "";
      const r = await api().get(`/api/v1/admin/accounts${qs}`);
      accounts.value = r.data;
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const fetchById = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get(`/api/v1/admin/accounts/${id}`);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const createAccount = async (data) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().post("/api/v1/admin/accounts", data);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const updateAccount = async (id, data) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().put(`/api/v1/admin/accounts/${id}`, data);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const deleteAccount = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().delete(`/api/v1/admin/accounts/${id}`);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const getBalance = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get(`/api/v1/admin/accounts/${id}/balance`);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const transfer = async (data) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().post("/api/v1/admin/accounts/transfer", data);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const createMovement = async (data) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().post("/api/v1/admin/account-movements", data);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const loadAccountsDx = async (options = {}, extraParams = {}) =>
    dxLoad("/api/v1/admin/accounts/dx", options, extraParams);

  const loadMovementsDx = async (options = {}, extraParams = {}) =>
    dxLoad("/api/v1/admin/account-movements/dx", options, extraParams);

  return {
    accounts,
    loading,
    error,
    fetchAccounts,
    fetchById,
    createAccount,
    updateAccount,
    deleteAccount,
    getBalance,
    transfer,
    createMovement,
    loadAccountsDx,
    loadMovementsDx,
  };
});
