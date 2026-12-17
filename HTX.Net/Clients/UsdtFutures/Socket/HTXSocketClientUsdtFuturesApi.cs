using CryptoExchange.Net.Clients;
using CryptoExchange.Net.Converters.MessageParsing;
using CryptoExchange.Net.Converters.MessageParsing.DynamicConverters;
using CryptoExchange.Net.Objects.Errors;
using CryptoExchange.Net.Objects.Sockets;
using CryptoExchange.Net.SharedApis;
using CryptoExchange.Net.Sockets;
using CryptoExchange.Net.Sockets.Default;
using HTX.Net.Clients.MessageHandlers;
using HTX.Net.Enums;
using HTX.Net.Interfaces.Clients.UsdtFuturesApi;
using HTX.Net.Objects.Internal;
using HTX.Net.Objects.Models;
using HTX.Net.Objects.Models.Socket;
using HTX.Net.Objects.Options;
using HTX.Net.Objects.Sockets.Queries;
using HTX.Net.Objects.Sockets.Subscriptions;
using System.Net.WebSockets;


namespace HTX.Net.Clients.UsdtFutures
{
    /// <inheritdoc />
    internal partial class HTXSocketClientUsdtFuturesApi : SocketApiClient<HTXEnvironment, HTXAuthenticationProvider, HTXCredentials>, IHTXSocketClientUsdtFuturesApi
    {
        private readonly Lazy<HTXSocketClientUsdtFuturesSharedApi> _sharedApi;

        protected override ErrorMapping ErrorMapping => HTXErrors.FuturesMapping;

        #region ctor
        internal HTXSocketClientUsdtFuturesApi(ILoggerFactory? loggerFactory, HTXSocketOptions options)
            : base(loggerFactory, HTXExchange.Metadata.Id, options.Environment.UsdtMarginSwapSocketBaseAddress, options, options.UsdtMarginSwapOptions)
        {
            KeepAliveInterval = TimeSpan.Zero;

            AddSystemSubscription(new HTXPingSubscription(_logger));
            AddSystemSubscription(new HTXOpPingSubscription(_logger));
            AddSystemSubscription(new HTXCloseSubscription(_logger));

            RateLimiter = HTXExchange.RateLimiter.UsdtConnection;

            _sharedApi = new(() => new HTXSocketClientUsdtFuturesSharedApi(this));
        }

        #endregion

        protected override IMessageSerializer CreateSerializer() => new SystemTextJsonMessageSerializer(SerializerOptions.WithConverters(HTXExchange._serializerContext));

        public override ISocketMessageHandler CreateMessageConverter(WebSocketMessageType messageType) => new HTXSocketUsdtFuturesMessageHandler();

        public IHTXSocketClientUsdtFuturesApiShared SharedClient => _sharedApi.Value;
        public IHTXSocketClientUsdtFuturesSharedApi SharedApi => _sharedApi.Value;

        /// <inheritdoc />
        public override string FormatSymbol(string baseAsset, string quoteAsset, TradingMode tradingMode, DateTime? deliverTime = null)
                => HTXExchange.FormatSymbol(baseAsset, quoteAsset, tradingMode, deliverTime);

        /// <inheritdoc />
        public override ReadOnlySpan<byte> PreprocessStreamMessage(SocketConnection connection, WebSocketMessageType type, ReadOnlySpan<byte> data)
        {
            if (type != WebSocketMessageType.Binary)
                return data;

            return data.DecompressGzip();
        }

        protected override Task<Query?> GetAuthenticationRequestAsync(SocketConnection connection)
        {
            return Task.FromResult(AuthenticationProvider!.GetAuthenticationQuery(this, connection, new Dictionary<string, object?> { { "version", "2" } }));
        }

        /// <inheritdoc />
        protected override HTXAuthenticationProvider CreateAuthenticationProvider(HTXCredentials credentials)
            => new HTXAuthenticationProvider(credentials, false);

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToKlineUpdatesAsync(string contractCode, KlineInterval period, Action<DataEvent<HTXSwapKline>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXDataEvent<HTXSwapKline>>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXSwapKline>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithSymbol(contractCode)
                        .WithStreamId(data.Channel)
                    );
            });

            var subscription = new HTXSubscription<HTXSwapKline>(_logger, this, $"market.{contractCode.ToUpperInvariant()}.kline.{EnumConverter.GetString(period)}", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-ws"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToOrderBookUpdatesAsync(string contractCode, int mergeStep, Action<DataEvent<HTXOrderBookUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXDataEvent<HTXOrderBookUpdate>>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXOrderBookUpdate>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithSymbol(contractCode)
                        .WithStreamId(data.Channel)
                        .WithSequenceNumber(data.Data.Version)
                    );
            });

            var subscription = new HTXSubscription<HTXOrderBookUpdate>(_logger, this, $"market.{contractCode.ToUpperInvariant()}.depth.step" + mergeStep, internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-ws"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToIncrementalOrderBookUpdatesAsync(string contractCode, bool snapshot, int limit, Action<DataEvent<HTXIncrementalOrderBookUpdate>> onData, CancellationToken ct = default)
        {
            var subscription = new HTXIncrementalOrderBookSubscription(_logger, this, snapshot, $"market.{contractCode.ToUpperInvariant()}.depth.size_{limit}.high_freq", x => onData(x.WithSymbol(contractCode)));
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-ws"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToTickerUpdatesAsync(string contractCode, Action<DataEvent<HTXSymbolTickUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXDataEvent<HTXSymbolTickUpdate>>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXSymbolTickUpdate>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithSymbol(contractCode)
                        .WithStreamId(data.Channel)
                    );
            });

            var subscription = new HTXSubscription<HTXSymbolTickUpdate>(_logger, this, $"market.{contractCode.ToUpperInvariant()}.detail", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-ws"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToBookTickerUpdatesAsync(string contractCode, Action<DataEvent<HTXBestOfferUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXDataEvent<HTXBestOfferUpdate>>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXBestOfferUpdate>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithSymbol(contractCode)
                        .WithStreamId(data.Channel)
                    );
            });

            var subscription = new HTXSubscription<HTXBestOfferUpdate>(_logger, this, $"market.{contractCode.ToUpperInvariant()}.bbo", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-ws"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToTradeUpdatesAsync(string contractCode, Action<DataEvent<HTXUsdtMarginSwapTradesUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXDataEvent<HTXUsdtMarginSwapTradesUpdate>>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapTradesUpdate>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithSymbol(contractCode)
                        .WithStreamId(data.Channel)
                    );
            });
            var subscription = new HTXSubscription<HTXUsdtMarginSwapTradesUpdate>(_logger, this, $"market.{contractCode.ToUpperInvariant()}.trade.detail", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-ws"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToIndexKlineUpdatesAsync(string contractCode, KlineInterval period, Action<DataEvent<HTXKline>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXDataEvent<HTXKline>>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXKline>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithSymbol(contractCode)
                        .WithStreamId(data.Channel)
                    );
            });
            var subscription = new HTXSubscription<HTXKline>(_logger, this, $"market.{contractCode.ToUpperInvariant()}.index.{EnumConverter.GetString(period)}", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("ws_index"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToPremiumIndexKlineUpdatesAsync(string contractCode, KlineInterval period, Action<DataEvent<HTXKline>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXDataEvent<HTXKline>>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXKline>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithSymbol(contractCode)
                        .WithStreamId(data.Channel)
                    );
            });
            var subscription = new HTXSubscription<HTXKline>(_logger, this, $"market.{contractCode.ToUpperInvariant()}.premium_index.{EnumConverter.GetString(period)}", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("ws_index"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToEstimatedFundingRateKlineUpdatesAsync(string contractCode, KlineInterval period, Action<DataEvent<HTXKline>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXDataEvent<HTXKline>>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXKline>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithSymbol(contractCode)
                        .WithStreamId(data.Channel)
                    );
            });
            var subscription = new HTXSubscription<HTXKline>(_logger, this, $"market.{contractCode.ToUpperInvariant()}.estimated_rate.{EnumConverter.GetString(period)}", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("ws_index"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToBasisUpdatesAsync(string contractCode, KlineInterval period, string priceType, Action<DataEvent<HTXUsdtMarginSwapBasisUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXDataEvent<HTXUsdtMarginSwapBasisUpdate>>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapBasisUpdate>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithSymbol(contractCode)
                        .WithStreamId(data.Channel)
                    );
            });
            var subscription = new HTXSubscription<HTXUsdtMarginSwapBasisUpdate>(_logger, this, $"market.{contractCode.ToUpperInvariant()}.basis.{EnumConverter.GetString(period)}.{priceType}", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("ws_index"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToMarkPriceKlineUpdatesAsync(string contractCode, KlineInterval period, Action<DataEvent<HTXKline>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXDataEvent<HTXKline>>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXKline>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithSymbol(contractCode)
                        .WithStreamId(data.Channel)
                    );
            });
            var subscription = new HTXSubscription<HTXKline>(_logger, this, $"market.{contractCode.ToUpperInvariant()}.mark_price.{EnumConverter.GetString(period)}", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("ws_index"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToLiquidationUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapLiquidationUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapLiquidationUpdate>((receiveTime, originalData, data) =>
            {
                if (data.Timestamp != null)
                    UpdateTimeOffset(data.Timestamp.Value);

                onData(
                    new DataEvent<HTXUsdtMarginSwapLiquidationUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });
            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapLiquidationUpdate>(_logger, this, "public.*.liquidation_orders", "public.*.liquidation_orders", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToFundingRateUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapFundingRateUpdate[]>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapFundingRateUpdateWrapper>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapFundingRateUpdate[]>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });
            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapFundingRateUpdateWrapper>(_logger, this, "public.*.funding_rate", "public.*.funding_rate", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToContractUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapContractUpdate[]>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapContractUpdateWrapper>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapContractUpdate[]>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });
            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapContractUpdateWrapper>(_logger, this, "public.*.contract_info", "public.*.contract_info", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToContractElementsUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapContractElementsUpdate[]>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapContractElementsUpdateWrapper>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapContractElementsUpdate[]>(HTXExchange.ExchangeName, data.Data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });
            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapContractElementsUpdateWrapper>(_logger, this, "public.*.contract_elements", "public.*.contract_elements", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToSystemStatusUpdatesAsync(Action<DataEvent<HTXStatusUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXStatusUpdate>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXStatusUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });
            var subscription = new HTXOpSubscription<HTXStatusUpdate>(_logger, this, "public.linear-swap.heartbeat", "public.linear-swap.heartbeat", internalHandler, false);
            return await SubscribeAsync(BaseAddress.AppendPath("center-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToOrderUpdatesAsync(MarginMode mode, Action<DataEvent<HTXUsdtMarginSwapOrderUpdate>> onData, CancellationToken ct = default)
        {
            if (mode == MarginMode.All)
                throw new ArgumentException("Mode should be either Cross or Isolated", nameof(mode));

            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapOrderUpdate>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapOrderUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });

            var topic = mode == MarginMode.Cross ? "orders_cross" : "orders";
            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapOrderUpdate>(_logger, this, topic, topic + ".*", internalHandler, true);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToIsolatedMarginBalanceUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapIsolatedBalanceUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapIsolatedBalanceUpdate>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapIsolatedBalanceUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });

            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapIsolatedBalanceUpdate>(_logger, this, "accounts", "accounts.*", internalHandler, true);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToCrossMarginBalanceUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapCrossBalanceUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapCrossBalanceUpdate>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapCrossBalanceUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });

            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapCrossBalanceUpdate>(_logger, this, "accounts_cross", "accounts_cross.*", internalHandler, true);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToIsolatedMarginPositionUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapIsolatedPositionUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapIsolatedPositionUpdate>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapIsolatedPositionUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });

            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapIsolatedPositionUpdate>(_logger, this, "positions", "positions.*", internalHandler, true);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToCrossMarginPositionUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapCrossPositionUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapCrossPositionUpdate>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapCrossPositionUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });

            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapCrossPositionUpdate>(_logger, this, "positions_cross", "positions_cross.*", internalHandler, true);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToIsolatedMarginUserTradeUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapIsolatedTradeUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapIsolatedTradeUpdate>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapIsolatedTradeUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });

            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapIsolatedTradeUpdate>(_logger, this, "matchOrders", "matchOrders.*", internalHandler, true);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToCrossMarginUserTradeUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapCrossTradeUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapCrossTradeUpdate>((receiveTime, originalData, data) =>
            {
                UpdateTimeOffset(data.Timestamp);

                onData(
                    new DataEvent<HTXUsdtMarginSwapCrossTradeUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });

            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapCrossTradeUpdate>(_logger, this, "matchOrders_cross", "matchOrders_cross.*", internalHandler, true);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToIsolatedMarginTriggerOrderUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapIsolatedTriggerOrderUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapIsolatedTriggerOrderUpdate>((receiveTime, originalData, data) =>
            {
                if (data.Timestamp != null)
                    UpdateTimeOffset(data.Timestamp.Value);

                onData(
                    new DataEvent<HTXUsdtMarginSwapIsolatedTriggerOrderUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });

            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapIsolatedTriggerOrderUpdate>(_logger, this, "trigger_order", "trigger_order.*", internalHandler, true);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToCrossMarginTriggerOrderUpdatesAsync(Action<DataEvent<HTXUsdtMarginSwapCrossTriggerOrderUpdate>> onData, CancellationToken ct = default)
        {
            var internalHandler = new Action<DateTime, string?, HTXUsdtMarginSwapCrossTriggerOrderUpdate>((receiveTime, originalData, data) =>
            {
                if (data.Timestamp != null)
                    UpdateTimeOffset(data.Timestamp.Value);

                onData(
                    new DataEvent<HTXUsdtMarginSwapCrossTriggerOrderUpdate>(HTXExchange.ExchangeName, data, receiveTime, originalData)
                        .WithUpdateType(SocketUpdateType.Update)
                        .WithDataTimestamp(data.Timestamp, GetTimeOffset())
                        .WithStreamId(data.Topic)
                    );
            });

            var subscription = new HTXOpSubscription<HTXUsdtMarginSwapCrossTriggerOrderUpdate>(_logger, this, "trigger_order_cross.*", "trigger_order_cross.*", internalHandler, true);
            return await SubscribeAsync(BaseAddress.AppendPath("linear-swap-notification"), subscription, ct).ConfigureAwait(false);
        }
    }
}
