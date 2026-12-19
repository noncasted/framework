mergeInto(LibraryManager.library, {
  InitSDK: function (version) {
    // to avoid warnings about Unity stringify beeing obsolete
    if (typeof UTF8ToString !== 'undefined') {
      window.unityStringify = UTF8ToString;
    } else {
      window.unityStringify = Pointer_stringify;
    }

    window.UnitySDK = {
      version: window.unityStringify(version),
      enableDebug: window.location.href.includes('sdk_debug=true'),
      pointerLockElement: undefined,
      unlockPointer: function () {
        try {
          this.pointerLockElement = document.pointerLockElement || null;
          if (this.pointerLockElement && document.exitPointerLock) {
            var exitResult = document.exitPointerLock();
            if (exitResult && typeof exitResult.catch === 'function') {
              exitResult.catch(function () {});
            }
            if (this.enableDebug) {
              this.log('Pointer lock released from', this.pointerLockElement);
            }
          }
        } catch (e) {
          this.logError('Error while unlocking pointer:', e);
        }
      },
      lockPointer: function () {
        if (this.pointerLockElement && this.pointerLockElement.requestPointerLock) {
          try {
            var lockResult = this.pointerLockElement.requestPointerLock();
            if (lockResult && typeof lockResult.catch === 'function') {
              lockResult.catch(function (e) {
                if (window.UnitySDK && window.UnitySDK.enableDebug) {
                  window.UnitySDK.logError('Pointer lock request rejected:', e);
                }
              });
            }
            if (this.enableDebug) {
              this.log('Pointer lock requested on', this.pointerLockElement);
            }
          } catch (e) {
            this.logError('Error while locking pointer:', e);
          }
        }
      },
      logError: function () {
        var args = Array.prototype.slice.call(arguments);
        args.unshift('[JsLib]');
        console.error.apply(console, args);
      },
      log: function () {
        var args = Array.prototype.slice.call(arguments);
        args.unshift('[JsLib]');
        console.log.apply(console, args);
      },
      joinRoomListener: function (inviteParams) {
        // check c# for more info regarding why params are forwarded like this
        var entries = Object.keys(inviteParams).map(function (key) {
          return { key: key, value: inviteParams[key] };
        });
        var payload = JSON.stringify({ entries: entries });
        SendMessage('CrazySDKSingleton', 'JSLibCallback_JoinRoomListener', payload);
      }
    };

    var initOptions = {
      wrapper: {
        engine: 'unity',
        sdkVersion: window.unityStringify(version)
      }
    };

    var initStarted = false;
    function startInit() {
      if (initStarted) {
        return;
      }
      initStarted = true;
      if (!window.CrazyGames || !window.CrazyGames.SDK || typeof window.CrazyGames.SDK.init !== 'function') {
        window.UnitySDK.logError('CrazyGames SDK is unavailable after script load');
        return;
      }
      try {
        window.CrazyGames.SDK.init(initOptions)
          .then(function () {
            SendMessage('CrazySDKSingleton', 'JSLibCallback_Init');
            window.CrazyGames.SDK.ad
              .hasAdblock()
              .then(function (result) {
                SendMessage('CrazySDKSingleton', 'JSLibCallback_AdblockDetectionResult', result ? 1 : 0);
              })
              .catch(function (error) {
                window.UnitySDK.logError('Error while checking adblock:', error);
                SendMessage('CrazySDKSingleton', 'JSLibCallback_AdblockDetectionResult', 0);
              });
            window.CrazyGames.SDK.game.addSettingsChangeListener(function (newSettings) {
              SendMessage('CrazySDKSingleton', 'JSLibCallback_SettingsChangeListener', JSON.stringify(newSettings));
            });
            if (window.CrazyGames.SDK.game.addQualityChangeListener) {
              window.CrazyGames.SDK.game.addQualityChangeListener(function (newQuality) {
                SendMessage('CrazySDKSingleton', 'JSLibCallback_QualityChangeListener', newQuality);
              });
            }
            window.CrazyGames.SDK.ad.addAdblockPopupListener(function (e) {
              if (e === 'open') {
                window.UnitySDK.unlockPointer();
              }
            });
          })
          .catch(function (error) {
            window.UnitySDK.logError('Error while initializing SDK:', error);
          });
      } catch (error) {
        window.UnitySDK.logError('Error while calling SDK.init:', error);
      }
    }

    if (window.CrazyGames && window.CrazyGames.SDK && typeof window.CrazyGames.SDK.init === 'function') {
      startInit();
    } else {
      var script = document.createElement('script');
      script.src = 'https://sdk.crazygames.com/crazygames-sdk-v3.js';
      script.addEventListener('load', startInit);
      script.addEventListener('error', function (error) {
        window.UnitySDK.logError('Error while loading CrazyGames SDK script:', error);
      });
      document.head.appendChild(script);
    }
  },

  RegisterAuthListenerSDK: function () {
    try {
      window.CrazyGames.SDK.user.addAuthListener(function (user) {
        SendMessage('CrazySDKSingleton', 'JSLibCallback_AuthListener', JSON.stringify({ userJson: JSON.stringify(user) }));
      });
    } catch (e) {
      window.UnitySDK.logError('Error while registering auth listener:', e);
    }
  },
  RegisterJoinRoomListenerSDK: function () {
    try {
      window.CrazyGames.SDK.game.addJoinRoomListener(window.UnitySDK.joinRoomListener);
    } catch (e) {
      window.UnitySDK.logError('Error while registering join room listener:', e);
    }
  },
  RemoveJoinRoomListenerSDK: function () {
    try {
      window.CrazyGames.SDK.game.removeJoinRoomListener(window.UnitySDK.joinRoomListener);
    } catch (e) {
      window.UnitySDK.logError('Error while removing join room listener:', e);
    }
  },

  /** SDK.ad module */
  RequestAdSDK: function (adType) {
    var adTypeStr = window.unityStringify(adType);
    var callbacks = {
      adStarted: function () {
        window.UnitySDK.unlockPointer();
        SendMessage('CrazySDKSingleton', 'JSLibCallback_AdStarted');
      },
      adFinished: function () {
        window.UnitySDK.lockPointer();
        SendMessage('CrazySDKSingleton', 'JSLibCallback_AdFinished');
      },
      adError: function (error) {
        SendMessage('CrazySDKSingleton', 'JSLibCallback_AdError', JSON.stringify(error));
        // closing the adblock popup results in an 'adError' with code 'adblock'
        // in this case lock pointer back (it is unlocked when the popup is opened)
        if (error && error.code === 'adblock') {
          window.UnitySDK.lockPointer();
        }
      }
    };
    try {
      var req = window.CrazyGames.SDK.ad.requestAd(adTypeStr, callbacks);
      if (req && typeof req.catch === 'function') {
        req.catch(function (e) {
          window.UnitySDK.logError('Error while requesting ad:', e);
          SendMessage('CrazySDKSingleton', 'JSLibCallback_AdError', JSON.stringify({ code: 'unknown', message: (e && e.message) || 'Unknown error' }));
        });
      }
    } catch (e) {
      window.UnitySDK.logError('Error while requesting ad:', e);
      SendMessage('CrazySDKSingleton', 'JSLibCallback_AdError', JSON.stringify({ code: 'unknown', message: (e && e.message) || 'Unknown error' }));
    }
  },

  /** SDK.banner module */
  RequestBannersSDK: function (bannersJSON) {
    var banners = JSON.parse(window.unityStringify(bannersJSON));
    try {
      window.CrazyGames.SDK.banner.requestOverlayBanners(banners, function (bannerId, message, error) {});
    } catch (e) {
      window.UnitySDK.logError('Error while requesting banners:', e);
    }
  },

  /** SDK.game module */
  GetInviteParamsSDK: function () {
    var inviteParams = null;
    try {
      inviteParams = window.CrazyGames.SDK.game.inviteParams;
    } catch (e) {
      window.UnitySDK.logError('Error while reading inviteParams:', e);
    }
    var inviteParamsJson = JSON.stringify(null);
    if (inviteParams !== null && inviteParams !== undefined) {
      var entries = Object.keys(inviteParams).map(function (key) {
        return { key: key, value: inviteParams[key] };
      });
      inviteParamsJson = JSON.stringify({ entries: entries });
    }
    var bufferSize = lengthBytesUTF8(inviteParamsJson) + 1;
    var buffer = _malloc(bufferSize);
    stringToUTF8(inviteParamsJson, buffer, bufferSize);
    return buffer;
  },
  HappyTimeSDK: function () {
    try {
      window.CrazyGames.SDK.game.happytime();
    } catch (e) {
      window.UnitySDK.logError('Error while calling happytime:', e);
    }
  },
  GameplayStartSDK: function () {
    try {
      window.CrazyGames.SDK.game.gameplayStart();
    } catch (e) {
      window.UnitySDK.logError('Error while calling gameplayStart:', e);
    }
  },
  GameplayStopSDK: function () {
    try {
      window.CrazyGames.SDK.game.gameplayStop();
    } catch (e) {
      window.UnitySDK.logError('Error while calling gameplayStop:', e);
    }
  },
  ReportGameCompletedPercentageSDK: function (percentage) {
    try {
      window.CrazyGames.SDK.game.reportGameCompletedPercentage(percentage);
    } catch (e) {
      window.UnitySDK.logError('Error while calling reportGameCompletedPercentage:', e);
    }
  },
  IsOfflineModeSDK: function () {
    try {
      return !!(window.CrazyGames && window.CrazyGames.SDK && window.CrazyGames.SDK.game && window.CrazyGames.SDK.game.isOfflineMode);
    } catch (e) {
      window.UnitySDK.logError('Error while reading isOfflineMode:', e);
      return false;
    }
  },
  // FORK: the flag of the SDK, the URL param instantJoin of the frame as upstream when the SDK has none.
  IsInstantMultiplayerSDK: function () {
    try {
      if (window.CrazyGames && window.CrazyGames.SDK && window.CrazyGames.SDK.game && window.CrazyGames.SDK.game.isInstantMultiplayer === true) {
        return true;
      }
    } catch (e) {
      window.UnitySDK.logError('Error while reading isInstantMultiplayer:', e);
    }
    return new URLSearchParams(window.location.search).get('instantJoin') === 'true';
  },
  RequestInviteUrlSDK: function (paramsStr) {
    var params = JSON.parse(window.unityStringify(paramsStr));
    var url = '';
    try {
      url = window.CrazyGames.SDK.game.inviteLink(params);
    } catch (e) {
      window.UnitySDK.logError('Error while requesting invite url:', e);
    }
    var bufferSize = lengthBytesUTF8(url) + 1;
    var buffer = _malloc(bufferSize);
    stringToUTF8(url, buffer, bufferSize);
    return buffer;
  },
  GetInviteLinkParamSDK: function (paramName) {
    var urlParams = new URLSearchParams(window.location.search);
    var paramValue = urlParams.get(window.unityStringify(paramName));
    if (paramValue === null) {
      paramValue = '';
    }
    var bufferSize = lengthBytesUTF8(paramValue) + 1;
    var buffer = _malloc(bufferSize);
    stringToUTF8(paramValue, buffer, bufferSize);
    return buffer;
  },
  ShowInviteButtonSDK: function (paramsStr) {
    var params = JSON.parse(window.unityStringify(paramsStr));
    var url = '';
    try {
      url = window.CrazyGames.SDK.game.showInviteButton(params);
    } catch (e) {
      window.UnitySDK.logError('Error while showing invite button:', e);
    }
    var bufferSize = lengthBytesUTF8(url) + 1;
    var buffer = _malloc(bufferSize);
    stringToUTF8(url, buffer, bufferSize);
    return buffer;
  },
  HideInviteButtonSDK: function () {
    try {
      window.CrazyGames.SDK.game.hideInviteButton();
    } catch (e) {
      window.UnitySDK.logError('Error while calling hideInviteButton:', e);
    }
  },
  GetGameQualitySDK: function () {
    var quality = 'balanced';
    try {
      quality = window.CrazyGames.SDK.game.quality || 'balanced';
    } catch (e) {
      window.UnitySDK.logError('Error while reading game quality:', e);
    }
    var bufferSize = lengthBytesUTF8(quality) + 1;
    var buffer = _malloc(bufferSize);
    stringToUTF8(quality, buffer, bufferSize);
    return buffer;
  },
  GetGameSettingsJSONSDK: function () {
    var settingsJson = '{}';
    try {
      settingsJson = JSON.stringify(window.CrazyGames.SDK.game.settings) || '{}';
    } catch (e) {
      window.UnitySDK.logError('Error while reading game settings:', e);
    }
    var bufferSize = lengthBytesUTF8(settingsJson) + 1;
    var buffer = _malloc(bufferSize);
    stringToUTF8(settingsJson, buffer, bufferSize);
    return buffer;
  },
  UpdateRoomSDK: function (paramsStr) {
    var params = JSON.parse(window.unityStringify(paramsStr));
    try {
      window.CrazyGames.SDK.game.updateRoom(params);
    } catch (e) {
      window.UnitySDK.logError('Error while updating room:', e);
    }
  },
  LeftRoomSDK: function () {
    try {
      window.CrazyGames.SDK.game.leftRoom();
    } catch (e) {
      window.UnitySDK.logError('Error while calling leftRoom:', e);
    }
  },
  SetGameContextSDK: function (contextStr) {
    var context = JSON.parse(window.unityStringify(contextStr));
    try {
      window.CrazyGames.SDK.game.setGameContext(context);
    } catch (e) {
      window.UnitySDK.logError('Error while calling setGameContext:', e);
    }
  },
  ClearGameContextSDK: function () {
    try {
      window.CrazyGames.SDK.game.clearGameContext();
    } catch (e) {
      window.UnitySDK.logError('Error while calling clearGameContext:', e);
    }
  },

  /** SDK.user module */
  IsUserAccountAvailableSDK: function () {
    try {
      return !!(window.CrazyGames && window.CrazyGames.SDK && window.CrazyGames.SDK.user && window.CrazyGames.SDK.user.isUserAccountAvailable);
    } catch (e) {
      window.UnitySDK.logError('Error while reading isUserAccountAvailable:', e);
      return false;
    }
  },
  ShowAuthPromptSDK: function () {
    try {
      Promise.resolve(window.CrazyGames.SDK.user.showAuthPrompt())
        .then(function (user) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_ShowAuthPrompt', JSON.stringify({ userJson: JSON.stringify(user) }));
        })
        .catch(function (error) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_ShowAuthPrompt', JSON.stringify({ errorJson: JSON.stringify(error) }));
        });
    } catch (e) {
      window.UnitySDK.logError('Error while calling showAuthPrompt:', e);
      SendMessage('CrazySDKSingleton', 'JSLibCallback_ShowAuthPrompt', JSON.stringify({ errorJson: JSON.stringify({ code: 'unknown', message: (e && e.message) || 'Unknown error' }) }));
    }
  },
  ShowAccountLinkPromptSDK: function () {
    try {
      Promise.resolve(window.CrazyGames.SDK.user.showAccountLinkPrompt())
        .then(function (response) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_ShowAccountLinkPrompt', JSON.stringify({ linkAccountResponseStr: JSON.stringify(response) }));
        })
        .catch(function (error) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_ShowAccountLinkPrompt', JSON.stringify({ errorJson: JSON.stringify(error) }));
        });
    } catch (e) {
      window.UnitySDK.logError('Error while calling showAccountLinkPrompt:', e);
      SendMessage('CrazySDKSingleton', 'JSLibCallback_ShowAccountLinkPrompt', JSON.stringify({ errorJson: JSON.stringify({ code: 'unknown', message: (e && e.message) || 'Unknown error' }) }));
    }
  },
  GetUserSDK: function () {
    try {
      Promise.resolve(window.CrazyGames.SDK.user.getUser())
        .then(function (user) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_GetUser', JSON.stringify({ userJson: JSON.stringify(user) }));
        })
        .catch(function (error) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_GetUser', JSON.stringify({ errorJson: JSON.stringify(error) }));
        });
    } catch (e) {
      window.UnitySDK.logError('Error while calling getUser:', e);
      SendMessage('CrazySDKSingleton', 'JSLibCallback_GetUser', JSON.stringify({ errorJson: JSON.stringify({ code: 'unknown', message: (e && e.message) || 'Unknown error' }) }));
    }
  },
  GetUserTokenSDK: function (signingKeyType) {
    var signingKeyTypeStr = window.unityStringify(signingKeyType);
    try {
      Promise.resolve(window.CrazyGames.SDK.user.getUserToken(signingKeyTypeStr ? { signingKeyType: signingKeyTypeStr } : undefined))
        .then(function (token) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_GetUserToken', JSON.stringify({ token: token }));
        })
        .catch(function (error) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_GetUserToken', JSON.stringify({ errorJson: JSON.stringify(error) }));
        });
    } catch (e) {
      window.UnitySDK.logError('Error while calling getUserToken:', e);
      SendMessage('CrazySDKSingleton', 'JSLibCallback_GetUserToken', JSON.stringify({ errorJson: JSON.stringify({ code: 'unknown', message: (e && e.message) || 'Unknown error' }) }));
    }
  },
  GetXsollaUserTokenSDK: function () {
    try {
      Promise.resolve(window.CrazyGames.SDK.user.getXsollaUserToken())
        .then(function (token) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_GetXsollaUserToken', JSON.stringify({ token: token }));
        })
        .catch(function (error) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_GetXsollaUserToken', JSON.stringify({ errorJson: JSON.stringify(error) }));
        });
    } catch (e) {
      window.UnitySDK.logError('Error while calling getXsollaUserToken:', e);
      SendMessage('CrazySDKSingleton', 'JSLibCallback_GetXsollaUserToken', JSON.stringify({ errorJson: JSON.stringify({ code: 'unknown', message: (e && e.message) || 'Unknown error' }) }));
    }
  },
  AddUserScoreSDK: function (score) {
    try {
      window.CrazyGames.SDK.user.addScore(score);
    } catch (e) {
      window.UnitySDK.logError('Error while calling addScore:', e);
    }
  },
  SubmitUserScoreSDK: function (score) {
    try {
      var payload = {
        encryptedScore: window.unityStringify(score)
      };

      window.CrazyGames.SDK.user.submitScore(payload);
    } catch (e) {
      window.UnitySDK.logError('Error while calling submitScore:', e);
    }
  },
  SubmitUserScoreV2SDK: function (encryptedScore, score) {
    try {
      var payload = {
        encryptedScore: window.unityStringify(encryptedScore),
        score: score
      };

      window.CrazyGames.SDK.user.submitScore(payload);
    } catch (e) {
      window.UnitySDK.logError('Error while calling submitScore:', e);
    }
  },
  ListFriendsSDK: function (page, size) {
    page = parseInt(page);
    size = parseInt(size);
    try {
      Promise.resolve(window.CrazyGames.SDK.user.listFriends({ page: page, size: size }))
        .then(function (friendsPage) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_ListFriends', JSON.stringify({ friendsPageJson: JSON.stringify(friendsPage) }));
        })
        .catch(function (error) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_ListFriends', JSON.stringify({ errorJson: JSON.stringify(error) }));
        });
    } catch (e) {
      window.UnitySDK.logError('Error while calling listFriends:', e);
      SendMessage('CrazySDKSingleton', 'JSLibCallback_ListFriends', JSON.stringify({ errorJson: JSON.stringify({ code: 'unknown', message: (e && e.message) || 'Unknown error' }) }));
    }
  },

  /** SDK.data module */
  DataClearSDK: function () {
    try {
      window.CrazyGames.SDK.data.clear();
    } catch (e) {
      window.UnitySDK.logError('Error while calling clear:', e);
    }
  },
  DataGetItemSDK: function (key) {
    var data = null;
    try {
      data = window.CrazyGames.SDK.data.getItem(window.unityStringify(key));
    } catch (e) {
      window.UnitySDK.logError('Error while calling getItem:', e);
    }
    var safe = data === null || data === undefined ? '' : String(data);
    var bufferSize = lengthBytesUTF8(safe) + 1;
    var buffer = _malloc(bufferSize);
    stringToUTF8(safe, buffer, bufferSize);
    return buffer;
  },
  DataHasKeySDK: function (key) {
    var data = null;
    try {
      data = window.CrazyGames.SDK.data.getItem(window.unityStringify(key));
    } catch (e) {
      window.UnitySDK.logError('Error while calling getItem:', e);
    }
    return data !== null;
  },
  DataRemoveItemSDK: function (key) {
    try {
      window.CrazyGames.SDK.data.removeItem(window.unityStringify(key));
    } catch (e) {
      window.UnitySDK.logError('Error while calling removeItem:', e);
    }
  },
  DataSetItemSDK: function (key, value) {
    try {
      window.CrazyGames.SDK.data.setItem(window.unityStringify(key), window.unityStringify(value));
    } catch (e) {
      window.UnitySDK.logError('Error while calling setItem:', e);
    }
  },

  /** SDK.analytics module */
  AnalyticsTrackOrderSDK: function (provider, order) {
    try {
      window.CrazyGames.SDK.analytics.trackOrder(window.unityStringify(provider), JSON.parse(window.unityStringify(order)));
    } catch (e) {
      window.UnitySDK.logError('Error while calling trackOrder:', e);
    }
  },

  /** SDK.store module */
  StoreBuyItemSDK: function (itemId) {
    try {
      window.CrazyGames.SDK.store
        .buyItem(window.unityStringify(itemId))
        .then(function (result) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreBuyItem', JSON.stringify({ purchaseResultJson: JSON.stringify(result) }));
        })
        .catch(function (error) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreBuyItem', JSON.stringify({ errorJson: JSON.stringify(error) }));
        });
    } catch (e) {
      window.UnitySDK.logError('Error while calling buyItem:', e);
      var error = { code: 'unexpectedError', message: e.message || 'Unknown error' };
      SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreBuyItem', JSON.stringify({ errorJson: JSON.stringify(error) }));
    }
  },
  StoreGetCatalogItemsSDK: function (limit, offset) {
    limit = parseInt(limit);
    offset = parseInt(offset);
    try {
      window.CrazyGames.SDK.store
        .getCatalogItems({ limit: limit, offset: offset })
        .then(function (catalogPage) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreGetCatalogItems', JSON.stringify({ catalogPageJson: JSON.stringify(catalogPage) }));
        })
        .catch(function (error) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreGetCatalogItems', JSON.stringify({ errorJson: JSON.stringify(error) }));
        });
    } catch (e) {
      window.UnitySDK.logError('Error while calling getCatalogItems:', e);
      var error = { code: 'unexpectedError', message: e.message || 'Unknown error' };
      SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreGetCatalogItems', JSON.stringify({ errorJson: JSON.stringify(error) }));
    }
  },
  StoreGetPlayerInventorySDK: function (limit, offset) {
    limit = parseInt(limit);
    offset = parseInt(offset);
    try {
      window.CrazyGames.SDK.store
        .getPlayerInventory({ limit: limit, offset: offset })
        .then(function (inventoryPage) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreGetPlayerInventory', JSON.stringify({ inventoryPageJson: JSON.stringify(inventoryPage) }));
        })
        .catch(function (error) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreGetPlayerInventory', JSON.stringify({ errorJson: JSON.stringify(error) }));
        });
    } catch (e) {
      window.UnitySDK.logError('Error while calling getPlayerInventory:', e);
      var error = { code: 'unexpectedError', message: e.message || 'Unknown error' };
      SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreGetPlayerInventory', JSON.stringify({ errorJson: JSON.stringify(error) }));
    }
  },
  StoreConsumeItemSDK: function (sku, quantity) {
    quantity = parseInt(quantity);
    try {
      window.CrazyGames.SDK.store
        .consumeItem(window.unityStringify(sku), quantity)
        .then(function () {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreConsumeItem', JSON.stringify({}));
        })
        .catch(function (error) {
          SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreConsumeItem', JSON.stringify({ errorJson: JSON.stringify(error) }));
        });
    } catch (e) {
      window.UnitySDK.logError('Error while calling consumeItem:', e);
      var error = { code: 'unexpectedError', message: e.message || 'Unknown error' };
      SendMessage('CrazySDKSingleton', 'JSLibCallback_StoreConsumeItem', JSON.stringify({ errorJson: JSON.stringify(error) }));
    }
  },
  StoreSetSandboxSDK: function (sandbox) {
    try {
      window.CrazyGames.SDK.store.setSandbox(sandbox === 1);
    } catch (e) {
      window.UnitySDK.logError('Error while calling setSandbox:', e);
    }
  },

  /** other */
  CopyToClipboardSDK: function (text) {
    try {
      var elem = document.createElement('textarea');
      elem.value = window.unityStringify(text);
      document.body.appendChild(elem);
      elem.select();
      elem.setSelectionRange(0, 99999);
      document.execCommand('copy');
      document.body.removeChild(elem);
    } catch (e) {
      window.UnitySDK.logError('Error while copying to clipboard:', e);
    }
  },
  SyncUnityGameDataSDK: function () {
    try {
      window.CrazyGames.SDK.data.syncUnityGameData();
    } catch (e) {
      window.UnitySDK.logError('Error while calling syncUnityGameData:', e);
    }
  },
  GetEnvironmentSDK: function () {
    var environment = 'disabled';
    try {
      environment = String(window.CrazyGames.SDK.environment || 'disabled');
    } catch (e) {
      window.UnitySDK.logError('Error while reading environment:', e);
    }
    var bufferSize = lengthBytesUTF8(environment) + 1;
    var buffer = _malloc(bufferSize);
    stringToUTF8(environment, buffer, bufferSize);
    return buffer;
  },
  GetSystemInfoSDK: function () {
    var systemInfoJson = '{}';
    try {
      systemInfoJson = JSON.stringify(window.CrazyGames.SDK.user.systemInfo) || '{}';
    } catch (e) {
      window.UnitySDK.logError('Error while reading systemInfo:', e);
    }
    var bufferSize = lengthBytesUTF8(systemInfoJson) + 1;
    var buffer = _malloc(bufferSize);
    stringToUTF8(systemInfoJson, buffer, bufferSize);
    return buffer;
  }
});
